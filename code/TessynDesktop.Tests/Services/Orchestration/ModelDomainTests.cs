using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;
using Xunit;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>TC.DOM.01 to TC.DOM.04 (FR.16.7): the domain of every kind of id.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ModelDomainTests : IAsyncLifetime
{
	private readonly OrchestrationFixture _f = new();

	public Task InitializeAsync() => _f.StartAsync();

	public Task DisposeAsync()
	{
		_f.Dispose();
		return Task.CompletedTask;
	}

	[Theory]
	[InlineData("api:kimi-k3", ModelDomainKind.Api)]
	[InlineData("gpt-x-sol", ModelDomainKind.Gpt)]
	[InlineData(OrchestrationFixture.Qwen, ModelDomainKind.Local)]
	[InlineData(OrchestrationFixture.Opus, ModelDomainKind.Claude)]
	[InlineData("opus", ModelDomainKind.Claude)]
	[InlineData("gpt-old-1", ModelDomainKind.Gpt)]
	[InlineData("o9-mini", ModelDomainKind.Gpt)]
	[InlineData("mymodel:7b", ModelDomainKind.Local)]
	[InlineData("some-id", ModelDomainKind.Claude)]
	[InlineData("default", ModelDomainKind.Claude)]
	[InlineData(null, ModelDomainKind.Claude)]
	[InlineData("  ", ModelDomainKind.Claude)]
	public void TC_DOM_01_Domain_of_every_id_kind(string? id, ModelDomainKind expected)
	{
		Assert.Equal(expected, _f.Catalog.DomainOf(id).Kind);
	}

	[Fact]
	public void TC_DOM_01_A_tag_in_no_list_is_local_but_not_available_and_a_listed_one_is_available()
	{
		Assert.False(_f.Catalog.DomainOf("mymodel:7b").IsAvailable);
		Assert.True(_f.Catalog.DomainOf(OrchestrationFixture.Qwen).IsAvailable);
		Assert.True(_f.Catalog.DomainOf("some-id").IsAvailable);
	}

	[Fact]
	public void TC_DOM_02_Catalog_membership_comes_first()
	{
		// A GPT-looking id that Ollama lists is local.
		_f.Ollama.Models = [OrchestrationFixture.Local("gpt-oss:20b", tools: true)];
		_f.Models.RefreshOllamaAsync(System.TimeSpan.FromTicks(-1)).GetAwaiter().GetResult();
		Assert.Equal(ModelDomainKind.Local, _f.Catalog.DomainOf("gpt-oss:20b").Kind);
		Assert.True(_f.Catalog.DomainOf("gpt-oss:20b").IsAvailable);

		// An api: id is api even when it looks like GPT, and "api:" is not read as a tag.
		Assert.Equal(ModelDomainKind.Api, _f.Catalog.DomainOf("api:gpt-5").Kind);

		// While the GPT list has not loaded, a GPT-looking id is still gpt (the FR.33.4 exception).
		_f.Gpt.Models = [];
		_f.Gpt.IsLoaded = false;
		Assert.Equal(ModelDomainKind.Gpt, _f.Catalog.DomainOf("gpt-x-sol").Kind);
	}

	[Fact]
	public void TC_DOM_03_The_endpoint_is_the_lower_case_host_without_the_port_and_the_key_name()
	{
		var kimi  = _f.Catalog.DomainOf("api:kimi-k3");
		var flash = _f.Catalog.DomainOf("api:deepseek-flash");
		var key   = _f.Catalog.DomainOf("api:other-key");
		var host  = _f.Catalog.DomainOf("api:other-host");

		Assert.Equal("openrouter.ai", kimi.Host);
		Assert.Equal("openrouter.ai", key.Host); // OpenRouter.ai:443
		Assert.Equal(kimi, flash);
		Assert.NotEqual(kimi, key);   // the same host, another key
		Assert.NotEqual(kimi, host);  // the same key, another host
		Assert.Equal("API: openrouter.ai, key 'openrouter'", kimi.Label);
		Assert.Equal("api:openrouter.ai#openrouter", kimi.LogKey);
	}

	[Fact]
	public void TC_DOM_03_An_api_model_not_in_the_registry_has_no_endpoint_and_tier_zero()
	{
		var unknown = _f.Catalog.DomainOf("api:nobody");
		Assert.Equal(ModelDomainKind.Api, unknown.Kind);
		Assert.Null(unknown.Host);
		Assert.Equal(ModelDomain.ApiUnregistered, unknown);
		Assert.Equal(0, _f.Tiers.GetTier("api:nobody"));
	}

	[Theory]
	[InlineData("OpenRouter.ai:443", "openrouter.ai")]
	[InlineData("https://OpenRouter.ai:443/api/v1/chat/completions", "openrouter.ai")]
	[InlineData("http://user:pw@Example.COM:8080/x?y#z", "example.com")]
	[InlineData("https://[::1]:11434/v1", "[::1]")]
	[InlineData("https://api.venice.ai/api/v1", "api.venice.ai")]
	public void TC_DOM_03_Host_helper(string url, string expected)
	{
		Assert.Equal(expected, ApiEndpointResolver.Host(url));
	}

	[Fact]
	public void TC_DOM_04_Labels_are_exact()
	{
		Assert.Equal("Claude (Anthropic)", ModelDomain.Claude.Label);
		Assert.Equal("GPT (ChatGPT plan)", ModelDomain.Gpt.Label);
		Assert.Equal("Local (Ollama)", ModelDomain.Local.Label);
		Assert.Equal("Local (Ollama)", ModelDomain.LocalUnavailable.Label);
		Assert.Equal("API: openrouter.ai, key 'openrouter'", ModelDomain.Api("OpenRouter.ai", "openrouter").Label);
		Assert.Equal("claude", ModelDomain.Claude.LogKey);
		Assert.Equal("gpt", ModelDomain.Gpt.LogKey);
		Assert.Equal("local", ModelDomain.Local.LogKey);
	}

	[Fact]
	public void TC_DOM_04_Key_names_compare_ignoring_case_and_hosts_ordinally()
	{
		Assert.Equal(ModelDomain.Api("h.test", "Key"), ModelDomain.Api("h.test", "KEY"));
		Assert.NotEqual(ModelDomain.Api("h.test", "key"), ModelDomain.Api("g.test", "key"));
		Assert.Equal(ModelDomain.Api("h.test", "Key").GetHashCode(), ModelDomain.Api("H.test", "KEY").GetHashCode());
	}
}
