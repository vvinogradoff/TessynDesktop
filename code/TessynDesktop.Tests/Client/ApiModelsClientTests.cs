using TessynDesktop.Client;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Tests.Contract;

namespace TessynDesktop.Tests.Client;

/// <summary>
/// The <c>apiKeys.*</c> and <c>apiModels.*</c> methods of <see cref="TessynClient"/> against a real loopback daemon (FR.34.5), and the shared rules
/// (<see cref="ApiEndpointResolver"/>, <see cref="ApiKeyRules"/>) that the WPF tab and the daemon both use.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiModelsClientTests : IDisposable
{
	private readonly ApiModelsAdminEnv _env = new();
	private readonly TdcpTestHost _host;

	public ApiModelsClientTests()
	{
		_host = new TdcpTestHost(_env.Dispatcher, bus: _env.Bus, runInfo: _env.RunInfo);
	}

	public void Dispose()
	{
		_host.Dispose();
		_env.Dispose();
	}

	private TessynClient NewClient() => new(new Uri(_host.BaseUrl + Constants.Agent.TdcpEndpointPath), TdcpTestHost.Token);

	private static ApiModelDto Model(string name, string key = "or-key", int? tier = 2) =>
		new(string.Empty, name, "https://openrouter.ai/api/v1", "vendor/model", key, ApiModelTypeDto.OpenAI, false, tier, 200_000, null, true, true, false, false);

	[Fact]
	public async Task Connect_ExposesTheApiModelsCapability_OnTheLoopbackHello()
	{
		await using var client = NewClient();

		await client.ConnectAsync();

		Assert.Contains(RemoteProtocol.ApiModelsApi.Capability, client.ServerInfo!.Capabilities);
	}

	[Fact]
	public async Task KeysAndModels_RoundTripOverTheWire()
	{
		await using var client = NewClient();
		await client.ConnectAsync();

		var set = await client.ApiKeysSetAsync("or-key", ApiModelsAdminEnv.KeyValue);
		var saved = await client.ApiModelsSaveAsync(Model("Flash"));
		var keys = await client.ApiKeysListAsync();
		var models = await client.ApiModelsListAsync();

		Assert.Equal("or-key", set.Name);
		Assert.Equal("api:flash", saved.Id);
		Assert.True(saved.HasKey);
		Assert.Equal(ApiModelsAdminEnv.KeyValue, _env.Keys.Load("or-key"));
		var key = Assert.Single(keys.Keys);
		Assert.Equal("or-key", key.Name);
		Assert.Equal(["api:flash"], key.UsedBy);
		var listed = Assert.Single(models.Models);
		Assert.Equal((200_000, true, ApiModelTypeDto.OpenAI, 2), (listed.ContextWindow, listed.SupportsVision, listed.Type, listed.Tier));

		var refused = await Assert.ThrowsAsync<TessynRpcException>(() => client.ApiKeysDeleteAsync("or-key"));
		Assert.Equal((RemoteProtocol.ErrorCodes.InvalidParams, "Key 'or-key' is used by: Flash."), (refused.Code, refused.Message));

		Assert.True((await client.ApiModelsDeleteAsync("api:flash")).Deleted);
		Assert.True((await client.ApiKeysDeleteAsync("or-key")).Deleted);
	}

	[Fact]
	public async Task ASaveWithoutATier_IsAnInvalidParamsError_NamingTheMember()
	{
		await using var client = NewClient();
		await client.ConnectAsync();

		var error = await Assert.ThrowsAsync<TessynRpcException>(() => client.ApiModelsSaveAsync(Model("Flash", tier: null)));

		Assert.Equal(RemoteProtocol.ErrorCodes.InvalidParams, error.Code);
		Assert.Contains("'tier'", error.Message);
	}

	[Fact]
	public async Task Test_AnswersTheTestersResult()
	{
		await using var client = NewClient();
		await client.ConnectAsync();
		_env.Tester.Result = new ApiModelTestResult(ApiModelTestOutcome.KeyRejected, "The provider answered 401.", TimeSpan.FromMilliseconds(321));

		var result = await client.ApiModelsTestAsync(Model("Draft"));

		Assert.Equal((ApiModelTestOutcomeDto.KeyRejected, "The provider answered 401.", 321L), (result.Outcome, result.Detail, result.ElapsedMs));
	}

	[Fact]
	public async Task TheChangedNotification_ArrivesAndIsReadByTheHelper()
	{
		await using var client = NewClient();
		var seen = new TaskCompletionSource<ApiModelsChangedPayload>(TaskCreationOptions.RunContinuationsAsynchronously);
		client.NotificationReceived += (_, n) =>
		{
			if (n.TryGetApiModelsChanged(out var payload))
				seen.TrySetResult(payload);
		};
		await client.ConnectAsync();

		await client.ApiKeysSetAsync("or-key", ApiModelsAdminEnv.KeyValue);

		Assert.Equal("keys", (await seen.Task.WaitAsync(TimeSpan.FromSeconds(10))).Reason);
	}

	// ---- The rules the WPF tab and the daemon share: one implementation in TessynDesktop.Protocol (decision A5) ----

	[Theory]
	[InlineData("https://openrouter.ai/api/v1", ApiModelType.OpenAI)]
	[InlineData("https://openrouter.ai/api/v1/chat/completions", ApiModelType.OpenAI)]
	[InlineData("https://api.example.com/v1/messages", ApiModelType.Anthropic)]
	[InlineData("https://api.example.com/V1/Messages/", ApiModelType.Anthropic)]
	[InlineData("https://api.example.com/anthropic/", ApiModelType.Anthropic)]
	[InlineData("http://localhost:11434/api/chat", ApiModelType.OpenAI)]
	[InlineData("https://host.example.com", ApiModelType.OpenAI)]
	[InlineData("  https://api.example.com/anthropic  ", ApiModelType.Anthropic)]
	[InlineData("", ApiModelType.OpenAI)]
	public void TheTypeIsDetectedFromThePastedUrl(string url, ApiModelType expected)
		=> Assert.Equal(expected, ApiEndpointResolver.DetectType(url));

	[Theory]
	[InlineData("https://api.example.com", true)]
	[InlineData("http://localhost:11434", true)]
	[InlineData("http://127.0.0.1:8080/v1", true)]
	[InlineData("http://[::1]:8080/v1", true)]
	[InlineData("ftp://x.example.com", false)]
	[InlineData("http://example.com", false)]
	[InlineData("https://", false)]
	[InlineData("", false)]
	[InlineData("not a url", false)]
	public void TheUrlRuleAcceptsHttpsAndLoopbackHttpOnly(string url, bool valid)
	{
		Assert.Equal(valid, ApiEndpointResolver.TryValidateUrl(url, out var error));
		Assert.Equal(valid, error == null);
	}

	[Theory]
	[InlineData("openrouter.ai", "openrouter")]
	[InlineData("https://api.example.com/v1", "example")]
	[InlineData("", "api-key")]
	public void ASuggestedKeyNameComesFromTheHostAndIsAlwaysValid(string url, string expected)
	{
		var name = ApiEndpointResolver.SuggestKeyName(url);
		Assert.Equal(expected, name);
		Assert.True(ApiKeyRules.IsValidName(name));
	}

	[Theory]
	[InlineData("or-key", true)]
	[InlineData("My key.1_x", true)]
	[InlineData(" lead", false)]
	[InlineData("trail ", false)]
	[InlineData("bad/name", false)]
	[InlineData("", false)]
	public void TheKeyNameRule(string name, bool valid)
		=> Assert.Equal(valid, ApiKeyRules.IsValidName(name));

	[Fact]
	public void TheKeyNameRuleLimitIs64()
	{
		Assert.True(ApiKeyRules.IsValidName(new string('a', 64)));
		Assert.False(ApiKeyRules.IsValidName(new string('a', 65)));
	}

	[Theory]
	[InlineData("sk-test-1", true)]
	[InlineData("  sk-test-1 \r\n", true)]
	[InlineData("a\nb", false)]
	[InlineData("", false)]
	[InlineData("   ", false)]
	public void TheKeyValueRuleIsAppliedToTheTrimmedValue(string value, bool valid)
		=> Assert.Equal(valid, ApiKeyRules.IsValidValue(ApiKeyRules.NormalizeValue(value)));

	[Fact]
	public void TheKeyValueRuleLimitIs8192()
	{
		Assert.True(ApiKeyRules.IsValidValue(new string('x', 8192)));
		Assert.False(ApiKeyRules.IsValidValue(new string('x', 8193)));
	}

	[Fact]
	public void ConstantsApiModelsAliasesTheSharedRuleConstants()
	{
		Assert.Same(ApiModelRuleConstants.LoopbackHosts, Constants.ApiModels.LoopbackHosts);
		Assert.Equal(ApiModelRuleConstants.UrlSchemeMessage, Constants.ApiModels.UrlSchemeMessage);
		Assert.Equal(ApiModelRuleConstants.MaxKeyValueLength, Constants.ApiModels.MaxKeyValueLength);
		Assert.Equal(ApiModelRuleConstants.TierRequiredMessage, Constants.ApiModels.TierRequiredMessage);
	}
}
