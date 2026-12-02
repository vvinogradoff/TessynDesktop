using System.Text.Json.Nodes;
using TessynDesktop.Services.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>count_tokens estimate (spec 4).</summary>
public class TokenEstimatorTests
{
	private readonly AnthropicTokenEstimator _estimator = new();

	private const string Weather = """{"name":"get_weather","description":"Get the weather","input_schema":{"type":"object","properties":{"city":{"type":"string"}}}}""";

	[Fact]
	public void PlainText_IsAboutThreeBytesPerToken()
	{
		var text = new string('a', 3000);

		var estimate = _estimator.Estimate($$$$"""{"messages":[{"role":"user","content":"{{{{text}}}}"}]}""");

		Assert.InRange(estimate, 1000, 1100);
	}

	[Fact]
	public void Tools_AddTheFixedOverhead()
	{
		var without = _estimator.Estimate("""{"messages":[{"role":"user","content":"hi"}]}""");
		var with = _estimator.Estimate($$$$"""{"messages":[{"role":"user","content":"hi"}],"tools":[{{{{Weather}}}}]}""");

		Assert.True(with - without >= 250);
	}

	[Fact]
	public void Images_CostAFixedAmount_RegardlessOfPayloadSize()
	{
		var small = _estimator.Estimate($$$$"""{"messages":[{"role":"user","content":[{"type":"image","source":{"type":"base64","media_type":"image/png","data":"AAAA"}}]}]}""");
		var big = _estimator.Estimate($$$$"""{"messages":[{"role":"user","content":[{"type":"image","source":{"type":"base64","media_type":"image/png","data":"{{{{new string('A', 200_000)}}}}"}}]}]}""");
		var none = _estimator.Estimate("""{"messages":[{"role":"user","content":[]}]}""");

		Assert.Equal(small, big);
		Assert.InRange(small - none, 800, 830);
	}

	[Fact]
	public void MoreContent_MeansMoreTokens_AndTheCalibrationRatioScales()
	{
		var a = _estimator.Estimate("""{"messages":[{"role":"user","content":"short"}]}""");
		var b = _estimator.Estimate("""{"messages":[{"role":"user","content":"a considerably longer message than the other one"}]}""");
		var scaled = _estimator.Estimate("""{"messages":[{"role":"user","content":"short"}]}""", calibrationRatio: 2.0);

		Assert.True(b > a);
		Assert.InRange(scaled, a * 2 - 1, a * 2 + 1);
	}

	[Fact]
	public void RealCliRequest_IsInTheRightOrderOfMagnitude()
	{
		var estimate = _estimator.Estimate(TranslationFixtures.Cli("R2-tool-loop.request.json"));

		// the scrubbed capture is much smaller than the original 18k-token request; it still has 14 full tool schemas
		Assert.InRange(estimate, 2000, 30000);
	}

	[Fact]
	public void ResponseBody_HasInputTokens()
	{
		Assert.Equal("""{"input_tokens":123}""", _estimator.BuildResponseJson(123));
	}

	[Fact]
	public void InvalidInput_Throws()
	{
		Assert.Throws<ArgumentException>(() => _estimator.Estimate("nope"));
	}

	[Fact]
	public void MissingMessages_IsStillAnEstimate()
	{
		Assert.True(_estimator.Estimate("{}") >= 0);
		Assert.NotNull(JsonNode.Parse(_estimator.BuildResponseJson(1)));
	}
}
