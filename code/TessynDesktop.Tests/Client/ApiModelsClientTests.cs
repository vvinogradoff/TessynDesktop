using TessynDesktop.Client;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.Tests.Contract;

namespace TessynDesktop.Tests.Client;

/// <summary>
/// The <c>apiKeys.*</c> and <c>apiModels.*</c> methods of <see cref="TessynClient"/> against a real loopback daemon (FR.34.5), and the rules the WPF tab checks first
/// (<see cref="ApiModelInputRules"/>) against the daemon's own (<see cref="ApiEndpointResolver"/>, <see cref="ApiKeyRules"/>).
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

	// â”€â”€ The WPF tab's rules against the daemon's â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

	[Theory]
	[InlineData("https://openrouter.ai/api/v1")]
	[InlineData("https://openrouter.ai/api/v1/")]
	[InlineData("https://openrouter.ai/api/v1/chat/completions")]
	[InlineData("https://api.example.com/v1/messages")]
	[InlineData("https://api.example.com/V1/Messages/")]
	[InlineData("https://api.example.com/anthropic")]
	[InlineData("https://api.example.com/anthropic/")]
	[InlineData("http://localhost:11434/api/chat")]
	[InlineData("http://localhost:11434")]
	[InlineData("https://host.example.com")]
	[InlineData("https://host.example.com/some/path")]
	[InlineData("  https://api.example.com/anthropic  ")]
	[InlineData("")]
	[InlineData("not a url")]
	public void TheRulesOfTheTab_AgreeWithTheDaemons_OnTypeUrlAndKeyName(string url)
	{
		Assert.Equal(ApiEndpointResolver.DetectType(url) == ApiModelType.Anthropic, ApiModelInputRules.DetectType(url) == ApiModelTypeDto.Anthropic);
		Assert.Equal(ApiEndpointResolver.SuggestKeyName(url), ApiModelInputRules.SuggestKeyName(url));
		var daemonOk = ApiEndpointResolver.TryValidateUrl(url, out var daemonError);
		Assert.Equal(daemonOk ? null : daemonError, ApiModelInputRules.ValidateUrl(url));
	}

	[Theory]
	[InlineData("ftp://x.example.com")]
	[InlineData("http://example.com")]
	[InlineData("http://127.0.0.1:8080/v1")]
	[InlineData("http://[::1]:8080/v1")]
	[InlineData("https://")]
	public void TheUrlChecks_AgreeWithTheDaemons(string url)
	{
		var daemonOk = ApiEndpointResolver.TryValidateUrl(url, out var daemonError);
		Assert.Equal(daemonOk ? null : daemonError, ApiModelInputRules.ValidateUrl(url));
	}

	[Theory]
	[InlineData("or-key")]
	[InlineData("My key.1_x")]
	[InlineData(" lead")]
	[InlineData("trail ")]
	[InlineData("bad/name")]
	[InlineData("naÃ¯ve")]
	[InlineData("Create newâ€¦")]
	[InlineData("")]
	public void TheKeyNameRule_AgreesWithTheDaemons(string name)
	{
		Assert.Equal(ApiKeyRules.IsValidName(name), ApiModelInputRules.IsValidKeyName(name));
		Assert.Equal(ApiKeyRules.IsValidName(new string('a', 64)), ApiModelInputRules.IsValidKeyName(new string('a', 64)));
		Assert.Equal(ApiKeyRules.IsValidName(new string('a', 65)), ApiModelInputRules.IsValidKeyName(new string('a', 65)));
	}

	[Theory]
	[InlineData("sk-test-1")]
	[InlineData("  sk-test-1 \r\n")]
	[InlineData("a\nb")]
	[InlineData("")]
	[InlineData("   ")]
	public void TheKeyValueRule_AgreesWithTheDaemons(string value)
	{
		Assert.Equal(ApiKeyRules.NormalizeValue(value), ApiModelInputRules.NormalizeKeyValue(value));
		Assert.Equal(ApiKeyRules.IsValidValue(ApiKeyRules.NormalizeValue(value)), ApiModelInputRules.IsValidKeyValue(ApiModelInputRules.NormalizeKeyValue(value)));
		Assert.Equal(ApiKeyRules.IsValidValue(new string('x', 8192)), ApiModelInputRules.IsValidKeyValue(new string('x', 8192)));
		Assert.Equal(ApiKeyRules.IsValidValue(new string('x', 8193)), ApiModelInputRules.IsValidKeyValue(new string('x', 8193)));
	}

	[Fact]
	public void TheTabsMessagesAndLimits_AreTheDaemons()
	{
		Assert.Equal(Constants.ApiModels.KeyNameInvalidMessage, ApiModelInputRules.KeyNameInvalidMessage);
		Assert.Equal(Constants.ApiModels.KeyValueInvalidMessage, ApiModelInputRules.KeyValueInvalidMessage);
		Assert.Equal(Constants.ApiModels.UrlRequiredMessage, ApiModelInputRules.UrlRequiredMessage);
		Assert.Equal(Constants.ApiModels.UrlNotAbsoluteMessage, ApiModelInputRules.UrlNotAbsoluteMessage);
		Assert.Equal(Constants.ApiModels.UrlSchemeMessage, ApiModelInputRules.UrlSchemeMessage);
		Assert.Equal(Constants.ApiModels.DisplayNameRequiredMessage, ApiModelInputRules.DisplayNameRequiredMessage);
		Assert.Equal(Constants.ApiModels.DisplayNameDuplicateMessage, ApiModelInputRules.DisplayNameDuplicateMessage);
		Assert.Equal(Constants.ApiModels.ModelNameRequiredMessage, ApiModelInputRules.ModelNameRequiredMessage);
		Assert.Equal(Constants.ApiModels.ApiKeyNameRequiredMessage, ApiModelInputRules.ApiKeyRequiredMessage);
		Assert.Equal(Constants.ApiModels.TierRequiredMessage, ApiModelInputRules.TierRequiredMessage);
		Assert.Equal(Constants.ApiModels.ContextWindowRangeMessage, ApiModelInputRules.ContextWindowRangeMessage);
		Assert.Equal(Constants.ApiModels.MaxOutputTokensRangeMessage, ApiModelInputRules.MaxOutputTokensRangeMessage);
		Assert.Equal(
			(Constants.ApiModels.MaxKeyNameLength, Constants.ApiModels.MaxKeyValueLength, Constants.ApiModels.MaxDisplayNameLength, Constants.ApiModels.MinContextWindow, Constants.ApiModels.MaxContextWindow, Constants.ApiModels.MaxMaxOutputTokens),
			(ApiModelInputRules.MaxKeyNameLength, ApiModelInputRules.MaxKeyValueLength, ApiModelInputRules.MaxDisplayNameLength, ApiModelInputRules.MinContextWindow, ApiModelInputRules.MaxContextWindow, ApiModelInputRules.MaxMaxOutputTokens));
	}
}


