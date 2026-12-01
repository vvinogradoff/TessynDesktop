using System.Collections.Generic;

namespace TessynDesktop.Models.Remote;

/// <summary>The endpoint type of an API model on the wire (FR.34.3): the Anthropic Messages protocol or OpenAI Chat Completions.</summary>
/// <remarks>Created by Claude</remarks>
public enum ApiModelTypeDto
{
	Anthropic = 0,
	OpenAI = 1,
}

/// <summary>A stored provider key as <c>apiKeys.list</c> reports it: the name and the ids of the models that use it. Never the value.</summary>
/// <param name="Name">The key name.</param>
/// <param name="UsedBy">The ids of the models that name this key.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiKeyInfoDto(string Name, IReadOnlyList<string> UsedBy);

/// <summary>Result of <c>apiKeys.list</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiKeysListResult(IReadOnlyList<ApiKeyInfoDto> Keys);

/// <summary>Result of <c>apiKeys.set</c>: the name only.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiKeySetResult(string Name);

/// <summary>Result of <c>apiKeys.delete</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiKeyDeleteResult(bool Deleted);

/// <summary>
/// An API model definition on the wire (FR.34.2). It carries the key's name, never a key value; <paramref name="HasKey"/> is read-only and ignored on save.
/// </summary>
/// <param name="Id">The <c>api:&lt;slug&gt;</c> id; empty on a model that is not saved yet.</param>
/// <param name="DisplayName">1-60 characters, unique among API models.</param>
/// <param name="EndpointUrl">The URL as pasted.</param>
/// <param name="ModelName">The provider's model id.</param>
/// <param name="ApiKeyName">The name of a stored key.</param>
/// <param name="Type">Anthropic or OpenAI.</param>
/// <param name="TypeSetByUser">True once the type was set by hand.</param>
/// <param name="Tier">The orchestration tier 0-4; required on save.</param>
/// <param name="ContextWindow">Optional, 1,000-10,000,000 tokens.</param>
/// <param name="MaxOutputTokens">Optional, 1-1,000,000 tokens.</param>
/// <param name="SupportsVision">Image input.</param>
/// <param name="SupportsReasoning">Reasoning efforts are offered.</param>
/// <param name="EchoReasoning">Only for Type OpenAI.</param>
/// <param name="HasKey">The named key is stored. Output only.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiModelDto(
	string Id,
	string DisplayName,
	string EndpointUrl,
	string ModelName,
	string ApiKeyName,
	ApiModelTypeDto Type,
	bool TypeSetByUser,
	int? Tier,
	int? ContextWindow,
	int? MaxOutputTokens,
	bool SupportsVision,
	bool SupportsReasoning,
	bool EchoReasoning,
	bool HasKey);

/// <summary>Result of <c>apiModels.list</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiModelsListResult(IReadOnlyList<ApiModelDto> Models);

/// <summary>Params of <c>apiModels.save</c> and <c>apiModels.test</c>: <c>{ model }</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiModelSaveRequest(ApiModelDto Model);

/// <summary>Result of <c>apiModels.delete</c>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiModelDeleteResult(bool Deleted);

/// <summary>The outcomes of the Test button (FR.34.8).</summary>
/// <remarks>Created by Claude</remarks>
public enum ApiModelTestOutcomeDto
{
	CallsTools = 0,
	AnswersButNoToolCall = 1,
	KeyRejected = 2,
	ModelUnknown = 3,
	Reachable = 4,
	Unreachable = 5,
}

/// <summary>Result of <c>apiModels.test</c>. The detail never holds a key.</summary>
/// <param name="Outcome">The outcome.</param>
/// <param name="Detail">A short text; says which request failed and why for a failure.</param>
/// <param name="ElapsedMs">The measured time.</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiModelTestResultDto(ApiModelTestOutcomeDto Outcome, string Detail, long ElapsedMs);

/// <summary>Payload of <c>apiModels.changed</c>: <c>models</c> after a model save or delete, <c>keys</c> after a key change.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ApiModelsChangedPayload(string Reason);
