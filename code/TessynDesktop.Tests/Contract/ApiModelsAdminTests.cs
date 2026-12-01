using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Contract;

/// <summary>
/// FR.34.5 and FR.34.26 on the wire (TC.AM.10 to TC.AM.14, the daemon half of TC.AM.65): the key store and the model definitions over TDCP.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiModelsAdminTests : IDisposable
{
	private readonly ApiModelsAdminEnv _env = new();

	public void Dispose() => _env.Dispose();

	private static int Code(JsonNode response) => response["error"]!["code"]!.GetValue<int>();
	private static string Message(JsonNode response) => response["error"]!["message"]!.GetValue<string>();

	private Task<JsonNode> SetKey(string name, string value = ApiModelsAdminEnv.KeyValue) =>
		_env.ResultAsync("apiKeys.set", new JsonObject { ["name"] = name, ["value"] = value });

	private async Task<string> SaveModel(string name, string key, int? tier = 1)
	{
		var saved = await _env.ResultAsync("apiModels.save", new JsonObject { ["model"] = ApiModelsAdminEnv.Model(name, key, tier) });
		return saved["id"]!.GetValue<string>();
	}

	// ── TC.AM.10 ─────────────────────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_10_KeysList_ReturnsNamesAndUsedByIds_NeverAValue()
	{
		await SetKey("or-key");
		await SetKey("lonely");
		var first = await SaveModel("Flash", "or-key");
		var second = await SaveModel("Pro", "or-key");

		var result = await _env.ResultAsync("apiKeys.list");

		Assert.Equal(
			"""{"keys":[{"name":"lonely","usedBy":[]},{"name":"or-key","usedBy":["api:flash","api:pro"]}]}""",
			result.ToJsonString());
		Assert.Equal(["api:flash", "api:pro"], [first, second]);
		Assert.DoesNotContain(ApiModelsAdminEnv.KeyValue, result.ToJsonString());
	}

	// ── TC.AM.11 ─────────────────────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_11_KeysSet_AnswersTheNameOnly_AndPublishesNoValue()
	{
		var response = await _env.CallAsync("apiKeys.set", new JsonObject { ["name"] = "or-key", ["value"] = "  " + ApiModelsAdminEnv.KeyValue + "\r\n" });

		Assert.Equal("""{"name":"or-key"}""", response["result"]!.ToJsonString());
		Assert.Equal(ApiModelsAdminEnv.KeyValue, _env.Keys.Load("or-key")); // trimmed when stored
		Assert.DoesNotContain(ApiModelsAdminEnv.KeyValue, response.ToJsonString());
		Assert.All(_env.Published, p => Assert.DoesNotContain(ApiModelsAdminEnv.KeyValue, p.Json));
	}

	[Theory]
	[InlineData("", "sk-test-1")]
	[InlineData(" lead", "sk-test-1")]
	[InlineData("trail ", "sk-test-1")]
	[InlineData("bad/name", "sk-test-1")]
	[InlineData("ok", "")]
	[InlineData("ok", "   ")]
	[InlineData("ok", "sk-test-1\nsk-test-2")]
	public async Task TC_AM_11_KeysSet_AnInvalidNameOrValue_IsInvalidParams_AndEchoesNoValue(string name, string value)
	{
		var response = await _env.CallAsync("apiKeys.set", new JsonObject { ["name"] = name, ["value"] = value });

		Assert.Equal(-32602, Code(response));
		Assert.DoesNotContain("sk-test-", response.ToJsonString());
		Assert.Empty(_env.Keys.ListNames());
	}

	[Fact]
	public async Task TC_AM_11_KeysSet_ATooLongValue_IsInvalidParams_WithoutTheValue()
	{
		var value = "sk-test-" + new string('x', Constants.ApiModels.MaxKeyValueLength);

		var response = await _env.CallAsync("apiKeys.set", new JsonObject { ["name"] = "ok", ["value"] = value });

		Assert.Equal(-32602, Code(response));
		Assert.DoesNotContain("sk-test-", response.ToJsonString());
	}

	[Fact]
	public async Task TC_AM_11_KeysSet_MissingParams_AreInvalidParams()
	{
		Assert.Equal(-32602, Code(await _env.CallAsync("apiKeys.set", new JsonObject { ["name"] = "ok" })));
		Assert.Equal(-32602, Code(await _env.CallAsync("apiKeys.set", new JsonObject { ["value"] = "sk-test-1" })));
	}

	// ── TC.AM.12 ─────────────────────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_12_KeysDelete_IsRefusedWhileAModelUsesTheKey_AndSucceedsAfterTheModelIsDeleted()
	{
		await SetKey("or-key");
		var id1 = await SaveModel("Flash", "or-key");
		await SaveModel("Pro Max", "or-key");

		var refused = await _env.CallAsync("apiKeys.delete", new JsonObject { ["name"] = "or-key" });

		Assert.Equal(-32602, Code(refused));
		Assert.Equal("Key 'or-key' is used by: Flash, Pro Max.", Message(refused));
		Assert.True(_env.Keys.Exists("or-key"));

		await _env.ResultAsync("apiModels.delete", new JsonObject { ["id"] = id1 });
		await _env.ResultAsync("apiModels.delete", new JsonObject { ["id"] = "api:pro-max" });
		var deleted = await _env.ResultAsync("apiKeys.delete", new JsonObject { ["name"] = "or-key" });

		Assert.Equal("""{"deleted":true}""", deleted.ToJsonString());
		Assert.False(_env.Keys.Exists("or-key"));
	}

	[Fact]
	public async Task TC_AM_12_KeysDelete_OfAnUnknownKey_AnswersDeletedFalse()
	{
		var result = await _env.ResultAsync("apiKeys.delete", new JsonObject { ["name"] = "nope" });

		Assert.Equal("""{"deleted":false}""", result.ToJsonString());
	}

	// ── TC.AM.13 ─────────────────────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_13_ModelsRoundTrip_WithHasKey()
	{
		await SetKey("or-key");

		var created = await _env.ResultAsync("apiModels.save", new JsonObject { ["model"] = ApiModelsAdminEnv.Model("Flash", "or-key", 2) });
		var withoutKey = await _env.ResultAsync("apiModels.save", new JsonObject { ["model"] = ApiModelsAdminEnv.Model("Other", "missing-key", 0) });

		Assert.Equal("api:flash", created["id"]!.GetValue<string>());
		Assert.True(created["hasKey"]!.GetValue<bool>());
		Assert.False(withoutKey["hasKey"]!.GetValue<bool>());
		Assert.Equal("openAI", created["type"]!.GetValue<string>());

		var update = ApiModelsAdminEnv.Model("Flash renamed", "or-key", 3);
		update["id"] = "api:flash";
		update["contextWindow"] = 128_000;
		var updated = await _env.ResultAsync("apiModels.save", new JsonObject { ["model"] = update });
		Assert.Equal("api:flash", updated["id"]!.GetValue<string>()); // the id never changes
		Assert.Equal("Flash renamed", updated["displayName"]!.GetValue<string>());

		var list = await _env.ResultAsync("apiModels.list");
		Assert.Equal(["api:flash", "api:other"], list["models"]!.AsArray().Select(m => m!["id"]!.GetValue<string>()).ToArray());
		Assert.Equal(128_000, list["models"]![0]!["contextWindow"]!.GetValue<int>());
		Assert.Equal(3, list["models"]![0]!["tier"]!.GetValue<int>());

		var deleted = await _env.ResultAsync("apiModels.delete", new JsonObject { ["id"] = "api:other" });
		Assert.Equal("""{"deleted":true}""", deleted.ToJsonString());
		Assert.Single((await _env.ResultAsync("apiModels.list"))["models"]!.AsArray());
		Assert.Equal("""{"deleted":false}""", (await _env.ResultAsync("apiModels.delete", new JsonObject { ["id"] = "api:other" })).ToJsonString());
	}

	[Fact]
	public async Task TC_AM_13_EveryModelSaveAndDelete_PublishesModelsChangedAndCatalogChanged()
	{
		await SetKey("or-key");
		var afterKey = _env.Published.ToArray();
		Assert.Equal([("apiModels.changed", """{"reason":"keys"}""")], afterKey);

		var id = await SaveModel("Flash", "or-key");
		await _env.ResultAsync("apiModels.delete", new JsonObject { ["id"] = id });

		Assert.Equal(
			[
				("apiModels.changed", """{"reason":"keys"}"""),
				("apiModels.changed", """{"reason":"models"}"""), ("catalog.changed", "{}"),
				("apiModels.changed", """{"reason":"models"}"""), ("catalog.changed", "{}"),
			],
			_env.Published);
	}

	[Fact]
	public async Task TC_AM_13_AKeyChange_PublishesKeysChanged_AndNoCatalogChanged()
	{
		await SetKey("or-key");
		await _env.ResultAsync("apiKeys.delete", new JsonObject { ["name"] = "or-key" });

		Assert.Equal(
			[("apiModels.changed", """{"reason":"keys"}"""), ("apiModels.changed", """{"reason":"keys"}""")],
			_env.Published);
	}

	[Fact]
	public async Task TC_AM_13_ARefusedDeleteOrSave_PublishesNothing()
	{
		await SetKey("or-key");
		await SaveModel("Flash", "or-key");
		var before = _env.Published.Count;

		await _env.CallAsync("apiKeys.delete", new JsonObject { ["name"] = "or-key" });
		await _env.CallAsync("apiModels.save", new JsonObject { ["model"] = ApiModelsAdminEnv.Model("", "or-key") });

		Assert.Equal(before, _env.Published.Count);
	}

	// ── TC.AM.65 (daemon half) ───────────────────────────────────────────────

	[Fact]
	public async Task TC_AM_65_SaveWithoutATier_IsInvalidParams_NamingTheMember()
	{
		var response = await _env.CallAsync("apiModels.save", new JsonObject { ["model"] = ApiModelsAdminEnv.Model("Flash", "or-key", tier: null) });

		Assert.Equal(-32602, Code(response));
		Assert.Contains("'tier'", Message(response));
		Assert.Empty(_env.Registry.GetAll());
	}

	[Fact]
	public async Task TC_AM_65_ATierOfFive_IsRefused()
	{
		var response = await _env.CallAsync("apiModels.save", new JsonObject { ["model"] = ApiModelsAdminEnv.Model("Flash", "or-key", tier: 5) });

		Assert.Equal(-32602, Code(response));
		Assert.Contains("'tier'", Message(response));
	}

	[Theory]
	[InlineData("displayName", "")]
	[InlineData("endpointUrl", "ftp://x.example.com")]
	[InlineData("modelName", "")]
	[InlineData("apiKeyName", "")]
	[InlineData("contextWindow", 10)]
	[InlineData("maxOutputTokens", 0)]
	public async Task TC_AM_13_AnInvalidMember_IsInvalidParams_NamingIt(string member, object value)
	{
		var model = ApiModelsAdminEnv.Model();
		model[member] = JsonValue.Create(value);

		var response = await _env.CallAsync("apiModels.save", new JsonObject { ["model"] = model });

		Assert.Equal(-32602, Code(response));
		Assert.Contains($"'{member}'", Message(response));
	}

	[Fact]
	public async Task TC_AM_13_ASaveNamingAnUnknownId_IsInvalidParams()
	{
		var model = ApiModelsAdminEnv.Model();
		model["id"] = "api:ghost";

		Assert.Equal(-32602, Code(await _env.CallAsync("apiModels.save", new JsonObject { ["model"] = model })));
	}

	[Fact]
	public async Task TC_AM_13_ASaveWithAnUnknownMember_OrNoModel_IsInvalidParams()
	{
		var model = ApiModelsAdminEnv.Model();
		model["apiKey"] = "sk-test-oops";

		var response = await _env.CallAsync("apiModels.save", new JsonObject { ["model"] = model });

		Assert.Equal(-32602, Code(response));
		Assert.DoesNotContain("sk-test-oops", response.ToJsonString());
		Assert.Equal(-32602, Code(await _env.CallAsync("apiModels.save", new JsonObject())));
	}

	// ── apiModels.test ───────────────────────────────────────────────────────

	[Fact]
	public async Task Test_RunsTheTesterOnTheUnsavedFields_AndAnswersOutcomeDetailAndTime()
	{
		var model = ApiModelsAdminEnv.Model("Draft", "not-stored-yet", tier: null);

		var result = await _env.ResultAsync("apiModels.test", new JsonObject { ["model"] = model });

		Assert.Equal("""{"outcome":"callsTools","detail":"Both requests worked.","elapsedMs":1234}""", result.ToJsonString());
		Assert.Equal("Draft", Assert.Single(_env.Tester.Tested).DisplayName);
		Assert.Empty(_env.Registry.GetAll());
	}

	[Fact]
	public async Task Test_WithoutATester_AnswersTestIsNotAvailable()
	{
		using var env = new ApiModelsAdminEnv(withTester: false);

		var response = await env.CallAsync("apiModels.test", new JsonObject { ["model"] = ApiModelsAdminEnv.Model() });

		Assert.Equal(-32000, Code(response));
		Assert.Equal("Test is not available", Message(response));
	}

	// ── TC.AM.14 ─────────────────────────────────────────────────────────────

	[Theory]
	[InlineData("apiKeys.list")]
	[InlineData("apiKeys.set")]
	[InlineData("apiKeys.delete")]
	[InlineData("apiModels.list")]
	[InlineData("apiModels.save")]
	[InlineData("apiModels.delete")]
	[InlineData("apiModels.test")]
	public async Task TC_AM_14_EverySevenMethods_IsUnknownOnTheRelay_AndKnownOnLoopback(string method)
	{
		var relay = await _env.CallAsync(method, new JsonObject(), TdcpTransport.Relay);
		var loopback = await _env.CallAsync(method, new JsonObject(), TdcpTransport.Loopback);

		Assert.Equal(-32601, Code(relay));
		Assert.NotEqual(-32601, loopback["error"]?["code"]?.GetValue<int>() ?? 0);
	}

	[Fact]
	public void TC_AM_14_TheSevenMethods_AreAllLoopbackOnly()
	{
		var registry = new TdcpMethodRegistry();
		new ApiModelsRpcModule(_env.Keys, _env.Registry).Register(registry);

		Assert.Equal(ApiModelsAdminEnv.MethodNames.Order(), registry.Entries.Select(e => e.Name).Order());
		Assert.All(registry.Entries, e => Assert.False(e.RemoteCallable));
	}

	[Fact]
	public async Task TC_AM_14_TheCapability_IsOnTheLoopbackHelloOnly()
	{
		var loopback = (await _env.CallAsync("client.hello", transport: TdcpTransport.Loopback))["result"]!["capabilities"]!.AsArray().Select(c => c!.GetValue<string>());
		var relay = (await _env.CallAsync("client.hello", transport: TdcpTransport.Relay))["result"]!["capabilities"]!.AsArray().Select(c => c!.GetValue<string>());

		Assert.Contains("apiModels.admin", loopback);
		Assert.DoesNotContain("apiModels.admin", relay);
	}

	[Fact]
	public void TC_AM_14_TheChangedEvent_IsLocalOnly_SoTheRelayConnectorDropsIt()
	{
		Assert.Contains("apiModels.changed", RemoteProtocol.AdminLocalOnlyEvents);
		Assert.Equal("apiModels.changed", RemoteProtocol.ApiModelsApi.ChangedEvent);
	}
}
