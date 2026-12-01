using TessynDesktop.Tests.ApiModels.Translation;

namespace TessynDesktop.Tests.ApiModels.Gateway;

/// <summary>TC.AM.80 (FR.34.27): the fake upstreams and the recorded fixtures exist and work together.</summary>
public sealed class HarnessTests
{
	[Fact]
	public async Task TC_AM_80_Both_fake_upstreams_run_on_their_own_loopback_ports_and_play_scripts()
	{
		using var env = new GatewayTestEnv();
		Assert.NotEqual(env.UpstreamA.Port, env.UpstreamB.Port);
		env.UpstreamA.Script = ctx => ctx.JsonAsync(200, "{\"a\":1}");
		env.UpstreamB.Script = ctx => ctx.JsonAsync(200, "{\"b\":2}");

		using var viaA = await env.PostAsync(env.ModelAId, GatewayTestEnv.CliBody());
		using var viaB = await env.PostAsync(env.ModelBId, GatewayTestEnv.CliBody(env.ModelBId), bearer: env.GatewayTokenB);

		Assert.Single(env.UpstreamA.Requests);
		Assert.Single(env.UpstreamB.Requests);
		Assert.Equal("{\"a\":1}", await viaA.Content.ReadAsStringAsync());
		Assert.Single(env.Factory.ProxiesAsked.Distinct());
	}

	[Fact]
	public void TC_AM_80_The_recorded_fixtures_are_available_to_the_tests()
	{
		Assert.False(string.IsNullOrEmpty(TranslationFixtures.OpenAi("C1-plain-text.stream.response.sse")));
		Assert.False(string.IsNullOrEmpty(TranslationFixtures.Cli("R3-tool-use.response.sse")));
	}

	[Fact]
	public void TC_AM_80_Test_keys_are_fake()
	{
		Assert.StartsWith("sk-test-", GatewayTestEnv.TestKey);
	}
}
