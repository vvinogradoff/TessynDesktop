using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace TessynDesktop.Services.ApiModels;

/// <summary>
/// Shortens an Anthropic Messages request by leaving out its oldest whole exchanges (FR.34.34).
/// <para>
/// Why this mechanism: the gateway is the only component that sees the provider's 400 and can retry inside the same HTTP request; the CLI
/// compacts only by its own count (<c>CLAUDE_CODE_AUTO_COMPACT_WINDOW</c>, FR.34.19) or after an error it recognises, and a bare 400 is
/// neither. Leaving out whole exchanges works on the Anthropic body, before the pass-through rewrite or the translation, so it serves both Types.
/// </para>
/// <para>
/// A cut is made only in front of a user message with no <c>tool_result</c> block: everything from there on is kept intact, so no
/// <c>tool_use</c> loses its <c>tool_result</c> and no <c>tool_result</c> loses its <c>tool_use</c>. The current exchange (from the last such
/// message) is never cut.
/// </para>
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class ApiConversationShrinker
{
	private const string MessagesProperty = "messages";
	private const string RoleProperty = "role";
	private const string ContentProperty = "content";
	private const string TypeProperty = "type";
	private const string TextProperty = "text";
	private const string UserRole = "user";
	private const string TextType = "text";
	private const string ToolResultType = "tool_result";

	/// <summary>
	/// Leaves out the fewest oldest exchanges that bring the estimate to <paramref name="targetTokens"/>, or as many as allowed when no cut
	/// reaches it. Null when nothing can be left out (no earlier exchange). <paramref name="body"/> is not changed.
	/// </summary>
	public static ApiShrinkResult? Shrink(JsonObject body, double targetTokens)
	{
		if (body[MessagesProperty] is not JsonArray messages || messages.Count < 2)
			return null;

		var lastFresh = LastFreshUserIndex(messages);
		if (lastFresh < 1)
			return null;

		var perMessage = messages.Select(m => ApiRequestSizeEstimator.Tokens(m)).ToArray();
		var suffix = new double[messages.Count + 1];
		for (var i = messages.Count - 1; i >= 0; i--)
			suffix[i] = suffix[i + 1] + perMessage[i];

		double fixedTokens = 0;
		foreach (var (name, value) in body)
			if (name != MessagesProperty)
				fixedTokens += ApiRequestSizeEstimator.Tokens(value) + name.Length / Constants.ApiModels.GuardCharsPerToken;

		// The first user message holds Claude Code's session context; keep it when it is small.
		var keepFirst = IsFreshUser(messages[0]) && perMessage[0] <= targetTokens * Constants.ApiModels.KeepFirstMessageRatio;
		var firstCost = keepFirst ? perMessage[0] : 0;
		var noteCost = ApiRequestSizeEstimator.Tokens(JsonValue.Create(Note(messages.Count)));

		var cut = -1;
		for (var i = keepFirst ? 2 : 1; i <= lastFresh; i++)
		{
			if (!IsFreshUser(messages[i]))
				continue;
			cut = i;
			if (fixedTokens + firstCost + noteCost + suffix[i] <= targetTokens)
				break;
		}

		if (cut < 0)
			return null;

		var dropped = cut - (keepFirst ? 1 : 0);
		if (dropped < 1)
			return null;

		var kept = new JsonArray();
		var head = new JsonArray();
		if (keepFirst)
			foreach (var block in Blocks(messages[0]))
				head.Add(block);
		head.Add(new JsonObject { [TypeProperty] = TextType, [TextProperty] = Note(dropped) });
		foreach (var block in Blocks(messages[cut]))
			head.Add(block);

		var first = (JsonObject)messages[cut]!.DeepClone();
		first[ContentProperty] = head;
		kept.Add(first);
		for (var i = cut + 1; i < messages.Count; i++)
			kept.Add(messages[i]?.DeepClone());

		var shortened = new JsonObject();
		foreach (var (name, value) in body)
			shortened[name] = name == MessagesProperty ? kept : value?.DeepClone();

		return new ApiShrinkResult(shortened, dropped, (int)System.Math.Ceiling(ApiRequestSizeEstimator.RequestTokens(shortened)));
	}

	/// <summary>The index of the last user message with no <c>tool_result</c> (the start of the current exchange), or -1.</summary>
	public static int LastFreshUserIndex(JsonArray messages)
	{
		for (var i = messages.Count - 1; i >= 0; i--)
			if (IsFreshUser(messages[i]))
				return i;
		return -1;
	}

	/// <summary>A user message that opens an exchange: its content is text or blocks without a <c>tool_result</c>.</summary>
	public static bool IsFreshUser(JsonNode? message)
	{
		if (message is not JsonObject obj || obj[RoleProperty] is not JsonValue role || !role.TryGetValue<string>(out var name) || name != UserRole)
			return false;

		return obj[ContentProperty] switch
		{
			JsonArray blocks => !blocks.OfType<JsonObject>().Any(b => b[TypeProperty] is JsonValue t && t.TryGetValue<string>(out var type) && type == ToolResultType),
			_ => true,
		};
	}

	private static IEnumerable<JsonNode?> Blocks(JsonNode? message)
	{
		var content = message?[ContentProperty];
		if (content is JsonArray blocks)
			return blocks.Select(b => b?.DeepClone()).ToList();
		if (content is JsonValue value && value.TryGetValue<string>(out var text))
			return [new JsonObject { [TypeProperty] = TextType, [TextProperty] = text }];
		return [];
	}

	private static string Note(int dropped) =>
		string.Format(CultureInfo.InvariantCulture, Constants.ApiModels.ShrinkNoteFormat, dropped);
}
