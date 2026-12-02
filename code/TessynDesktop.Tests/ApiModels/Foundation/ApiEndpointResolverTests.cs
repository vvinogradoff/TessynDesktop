using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Foundation;

/// <summary>FR.34.3: every table row, the forced types, URL validation and key-name suggestions.</summary>
public class ApiEndpointResolverTests
{
	[Theory]
	[InlineData("https://openrouter.ai/api/v1/chat/completions", ApiModelType.OpenAI, "https://openrouter.ai/api/v1/chat/completions")]
	[InlineData("https://openrouter.ai/api/v1/chat/completions/", ApiModelType.OpenAI, "https://openrouter.ai/api/v1/chat/completions")]
	[InlineData("https://api.x.com/v1/messages", ApiModelType.Anthropic, "https://api.x.com")]
	[InlineData("https://api.x.com/v1/messages/", ApiModelType.Anthropic, "https://api.x.com")]
	[InlineData("https://api.z.ai/api/anthropic", ApiModelType.Anthropic, "https://api.z.ai/api/anthropic")]
	[InlineData("https://api.z.ai/api/anthropic/", ApiModelType.Anthropic, "https://api.z.ai/api/anthropic")]
	[InlineData("http://localhost:11434/api/chat", ApiModelType.OpenAI, "http://localhost:11434/v1/chat/completions")]
	[InlineData("https://openrouter.ai/api/v1", ApiModelType.OpenAI, "https://openrouter.ai/api/v1/chat/completions")]
	[InlineData("https://openrouter.ai/api/v1/", ApiModelType.OpenAI, "https://openrouter.ai/api/v1/chat/completions")]
	[InlineData("https://api.deepseek.com", ApiModelType.OpenAI, "https://api.deepseek.com/v1/chat/completions")]
	[InlineData("https://api.deepseek.com/", ApiModelType.OpenAI, "https://api.deepseek.com/v1/chat/completions")]
	[InlineData("http://localhost:8080", ApiModelType.OpenAI, "http://localhost:8080/v1/chat/completions")]
	[InlineData("https://host.example/openai", ApiModelType.OpenAI, "https://host.example/openai/chat/completions")]
	public void Row_DetectsTypeAndUrl(string pasted, ApiModelType type, string expected)
	{
		Assert.Equal(type, ApiEndpointResolver.DetectType(pasted));
		var endpoint = ApiEndpointResolver.Resolve(pasted, type);
		Assert.Equal(type, endpoint.Type);
		Assert.Equal(new Uri(expected), endpoint.Url);
	}

	[Fact]
	public void OpenRouter_IsOpenAi_NoSpecialCase()
		=> Assert.Equal(ApiModelType.OpenAI, ApiEndpointResolver.DetectType("https://openrouter.ai/api"));

	[Fact]
	public void FirstMatchWins_ChatCompletionsBeforeV1()
		=> Assert.Equal("https://h.example/v1/chat/completions", ApiEndpointResolver.Resolve("https://h.example/v1/chat/completions", ApiModelType.OpenAI).Url.ToString());

	[Fact]
	public void AnthropicOnlyWhenUrlSaysSo()
	{
		Assert.Equal(ApiModelType.OpenAI, ApiEndpointResolver.DetectType("https://api.anthropic.com"));
		Assert.Equal(ApiModelType.OpenAI, ApiEndpointResolver.DetectType("https://api.anthropic.com/v1"));
		Assert.Equal(ApiModelType.Anthropic, ApiEndpointResolver.DetectType("https://api.anthropic.com/v1/messages"));
	}

	[Theory]
	[InlineData("https://h.example/v1/chat/completions", "https://h.example")]
	[InlineData("https://h.example/v1/chat/completions/", "https://h.example")]
	[InlineData("https://h.example/api/v1", "https://h.example/api")]
	[InlineData("https://h.example", "https://h.example")]
	[InlineData("https://h.example/other", "https://h.example/other")]
	[InlineData("https://h.example/api/chat", "https://h.example/api/chat")]
	public void ForcedAnthropic_StripsChatCompletionsMessagesOrV1(string pasted, string expectedBase)
	{
		var endpoint = ApiEndpointResolver.Resolve(pasted, ApiModelType.Anthropic);
		Assert.Equal(ApiModelType.Anthropic, endpoint.Type);
		Assert.Equal(expectedBase, endpoint.Url.ToString().TrimEnd('/'));
	}

	[Theory]
	[InlineData("https://api.x.com/v1/messages", "https://api.x.com/v1/messages/chat/completions")]
	[InlineData("https://api.z.ai/api/anthropic", "https://api.z.ai/api/anthropic/chat/completions")]
	public void ForcedOpenAiOnAnthropicRow_UsesAnythingElseRow(string pasted, string expected)
	{
		var endpoint = ApiEndpointResolver.Resolve(pasted, ApiModelType.OpenAI);
		Assert.Equal(ApiModelType.OpenAI, endpoint.Type);
		Assert.Equal(new Uri(expected), endpoint.Url);
	}

	[Fact]
	public void ForcedOpenAiOnOpenAiRow_KeepsTheRow()
		=> Assert.Equal(new Uri("https://h.example/v1/chat/completions"), ApiEndpointResolver.Resolve("https://h.example", ApiModelType.OpenAI).Url);

	[Fact]
	public void Resolve_RejectsNonAbsoluteUrl()
		=> Assert.Throws<ArgumentException>(() => ApiEndpointResolver.Resolve("not a url", ApiModelType.OpenAI));

	[Theory]
	[InlineData("https://openrouter.ai/api/v1", true)]
	[InlineData("http://localhost:11434", true)]
	[InlineData("http://127.0.0.1:8080/v1", true)]
	[InlineData("http://[::1]:8080/v1", true)]
	[InlineData("http://example.com/v1", false)]
	[InlineData("http://192.168.1.5/v1", false)]
	[InlineData("ftp://example.com", false)]
	[InlineData("example.com/v1", false)]
	[InlineData("", false)]
	[InlineData("   ", false)]
	public void TryValidateUrl(string url, bool valid)
	{
		Assert.Equal(valid, ApiEndpointResolver.TryValidateUrl(url, out var error));
		Assert.Equal(valid, error is null);
	}

	[Theory]
	[InlineData("https://openrouter.ai/api/v1", "openrouter")]
	[InlineData("https://api.deepseek.com", "deepseek")]
	[InlineData("https://www.example.org/x", "example")]
	[InlineData("https://open.bigmodel.cn/api/paas/v4", "bigmodel")]
	[InlineData("http://localhost:11434", "localhost")]
	[InlineData("http://127.0.0.1:8080", "127.0.0.1")]
	[InlineData("garbage ::", "api-key")]
	[InlineData("", "api-key")]
	public void SuggestKeyName_IsValid(string url, string expected)
	{
		var name = ApiEndpointResolver.SuggestKeyName(url);
		Assert.Equal(expected, name);
		Assert.True(ApiKeyRules.IsValidName(name));
	}
}
