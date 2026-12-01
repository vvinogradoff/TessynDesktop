using System.Text.Json.Nodes;
using Tessyn.Web.E2E.Tests.Harness;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;

namespace Tessyn.Web.E2E.Tests;

/// <summary>TC.AM.76: API models in the web client through the relay (FR.34.25, FR.34.26).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class StackApiModelsTests
{
	private const string ApiId = "api:deepseek-v4-flash";
	private const string KeyValue = "sk-test-0123456789";

	private static JsonNode P(string json) => JsonNode.Parse(json)!;

	private static void DefineApiModel(WebStack stack)
	{
		stack.Daemon.Get<IApiKeyStore>().Save("or-test", KeyValue);
		stack.Daemon.Get<IApiModelRegistry>().Save(new ApiModelDefinition
		{
			DisplayName = "DeepSeek V4 Flash", EndpointUrl = "https://upstream-a.test/anthropic", ModelName = "deepseek/deepseek-v4.1-flash-1017",
			ApiKeyName = "or-test", Type = ApiModelType.Anthropic, Tier = 2,
		});
	}

	[Fact]
	public async Task TC_AM_76_catalog_get_through_the_relay_lists_the_api_model_without_key_name_or_url()
	{
		await using var stack = await WebStack.StartAsync();
		DefineApiModel(stack);
		var browser = await stack.LoginAsync();

		var catalog = await stack.RpcAsync(browser, "catalog.get");

		var model = catalog["models"]!.AsArray().Single(m => m!["id"]!.GetValue<string>() == ApiId)!.AsObject();
		Assert.Equal("DeepSeek V4 Flash", model["displayName"]!.GetValue<string>());
		Assert.Equal("api", model["provider"]!.GetValue<string>());
		Assert.Equal("claude", model["engine"]!.GetValue<string>());
		Assert.Equal(["max", "high", "medium", "low"], model["efforts"]!.AsArray().Select(e => e!["id"]!.GetValue<string>()));

		var text = catalog.ToJsonString();
		foreach (var secret in new[] { "upstream-a.test", "or-test", KeyValue, "deepseek/deepseek-v4.1-flash-1017", "apiKey", "endpoint", "price" })
			Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
	}

	[Theory]
	[InlineData("apiKeys.list", "{}")]
	[InlineData("apiKeys.set", """{"name":"or-test","value":"sk-other"}""")]
	[InlineData("apiKeys.delete", """{"name":"or-test"}""")]
	[InlineData("apiModels.list", "{}")]
	[InlineData("apiModels.save", """{"model":{"displayName":"X"}}""")]
	[InlineData("apiModels.test", """{"id":"api:deepseek-v4-flash"}""")]
	public async Task TC_AM_76_the_admin_methods_are_not_reachable_through_the_relay(string method, string json)
	{
		await using var stack = await WebStack.StartAsync();
		DefineApiModel(stack);
		var browser = await stack.LoginAsync();

		var response = await stack.RpcRawAsync(browser, method, P(json));

		Assert.Equal(-32601, WebStack.ErrorCode(response));
		Assert.Equal("or-test", Assert.Single(stack.Daemon.Get<IApiKeyStore>().ListNames()));   // nothing was changed
	}

	[Fact]
	public async Task TC_AM_76_a_per_turn_api_model_of_the_web_is_accepted_and_reaches_the_cli_as_the_api_id()
	{
		await using var stack = await WebStack.StartAsync();
		DefineApiModel(stack);
		var browser = await stack.LoginAsync();
		var id = stack.Seed.BetaId;

		var send = await stack.RpcAsync(browser, "session.send", P($$"""{"nodeId":"{{id}}","text":"Hello via API","modelId":"{{ApiId}}","effort":"high"}"""));

		Assert.True(send["accepted"]!.GetValue<bool>());
		var call = await WebStack.PollAsync(async () => await Task.FromResult(stack.Daemon.Process.Snapshot().FirstOrDefault()));
		Assert.Equal(ApiId, call.Model);
	}
}
