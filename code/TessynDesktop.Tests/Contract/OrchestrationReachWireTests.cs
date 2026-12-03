using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Contract;

/// <summary>
/// FR.16.16 on the wire (TC.DOM.39, TC.DOM.40; tdcp-spec 10.A14): <c>settings.general</c> carries <c>orchestrationReach</c> and
/// <c>orchestrationReachAreDefaults</c> (the golden files <c>settings.get.general*.json</c> hold the shape); a patch writes a normalised table, a reset drops it, the
/// two cannot be combined; the members are loopback only; the table round-trips through appsettings.json.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class OrchestrationReachWireTests : IAsyncLifetime
{
	private readonly CodexWireEnv _env = new();

	public Task InitializeAsync() => Task.CompletedTask;

	public async Task DisposeAsync() => await _env.DisposeAsync();

	private async Task<JsonNode> ValuesAsync() => (await _env.CallAsync("settings.get", """{"section":"general"}"""))["values"]!;

	private static string[] Targets(JsonNode values, string caller) =>
		[.. values["orchestrationReach"]!.AsArray().Single(r => (string)r!["caller"]! == caller)!["targets"]!.AsArray().Select(t => (string)t!)];

	[Fact]
	public async Task A_fresh_settings_file_answers_the_defaults_and_the_flag()
	{
		var values = await ValuesAsync();

		Assert.Equal(["claude", "gpt", "api", "local"], values["orchestrationReach"]!.AsArray().Select(r => (string)r!["caller"]!));
		Assert.Equal(["claude", "apiOtherEndpoints", "local"], Targets(values, "claude"));
		Assert.Equal(["apiSameEndpoint", "local"], Targets(values, "api"));
		Assert.True((bool)values["orchestrationReachAreDefaults"]!);
		Assert.Null(_env.Settings.Settings.OrchestrationReach);
	}

	[Fact]
	public async Task A_written_table_is_normalised_stored_and_answered_with_the_flag_off()
	{
		// Claude may start GPT; the GPT row turns its always cell off and a n/a cell on; the local row is missing.
		var update = await _env.CallAsync("settings.update", """
			{"section":"general","baseVersion":1,"patch":{"orchestrationReach":[
			  {"caller":"claude","targets":["gpt","local"]},
			  {"caller":"gpt","targets":["apiSameEndpoint","local"]},
			  {"caller":"claude","targets":["claude"]}]}}
			""");
		var values = await ValuesAsync();

		Assert.Equal(2, (long)update["version"]!);
		Assert.Equal(["claude", "gpt", "local"], Targets(values, "claude"));     // always on; the first Claude row won; enum order
		Assert.Equal(["gpt", "local"], Targets(values, "gpt"));                  // always on, n/a dropped
		Assert.Equal(["apiSameEndpoint", "local"], Targets(values, "api"));      // missing row = defaults
		Assert.Equal(["local"], Targets(values, "local"));
		Assert.False((bool)values["orchestrationReachAreDefaults"]!);
		Assert.NotNull(_env.Settings.Settings.OrchestrationReach);
		Assert.Equal(4, _env.Settings.Settings.OrchestrationReach!.Count);
	}

	[Fact]
	public async Task A_table_that_equals_the_defaults_is_stored_as_written_like_the_tier_table_and_the_flag_is_on()
	{
		await _env.CallAsync("settings.update", """{"section":"general","baseVersion":1,"patch":{"orchestrationReach":[{"caller":"claude","targets":["claude","apiOtherEndpoints","local"]}]}}""");

		Assert.NotNull(_env.Settings.Settings.OrchestrationReach);   // the GPT tier precedent: only a reset leaves null
		Assert.True((bool)(await ValuesAsync())["orchestrationReachAreDefaults"]!);
	}

	[Fact]
	public async Task Reset_drops_the_stored_table_and_the_change_event_names_the_section()
	{
		using var sse = await _env.Host.OpenStreamAsync();
		await _env.CallAsync("settings.update", """{"section":"general","baseVersion":1,"patch":{"orchestrationReach":[{"caller":"gpt","targets":["gpt","claude"]}]}}""");
		await CodexWireEnv.NextAsync(sse, "settings.changed");

		await _env.CallAsync("settings.update", """{"section":"general","baseVersion":2,"patch":{"resetOrchestrationReach":true}}""");
		var changed = await CodexWireEnv.NextAsync(sse, "settings.changed");
		var values = await ValuesAsync();

		Assert.Equal(("general", 3L), ((string)changed.Params!["section"]!, (long)changed.Params["version"]!));
		Assert.Null(_env.Settings.Settings.OrchestrationReach);
		Assert.Equal(["gpt", "local"], Targets(values, "gpt"));
		Assert.True((bool)values["orchestrationReachAreDefaults"]!);
	}

	[Theory]
	[InlineData("""{"orchestrationReach":[{"caller":"claude","targets":["claude"]}],"resetOrchestrationReach":true}""")]  // not combinable
	[InlineData("""{"orchestrationReach":[{"caller":"mainframe","targets":["claude"]}]}""")]                              // unknown caller
	[InlineData("""{"orchestrationReach":[{"caller":"claude","targets":["everything"]}]}""")]                              // unknown target
	[InlineData("""{"orchestrationReachAreDefaults":false}""")]                                                            // read-only
	public async Task Invalid_reach_patches_are_invalid_params_and_change_nothing(string patch)
	{
		var response = await _env.CallRawAsync("settings.update", $$"""{"section":"general","baseVersion":1,"patch":{{patch}}}""");

		Assert.Equal(-32602, response["error"]!["code"]!.GetValue<int>());
		Assert.Null(_env.Settings.Settings.OrchestrationReach);
	}

	[Fact]
	public async Task The_relay_does_not_serve_the_settings_methods_so_the_table_cannot_be_edited_remotely()
	{
		var response = await _env.CallRawAsync("settings.update",
			"""{"section":"general","baseVersion":1,"patch":{"orchestrationReach":[{"caller":"claude","targets":["gpt"]}]}}""", TdcpTransport.Relay);

		Assert.Equal(-32601, response["error"]!["code"]!.GetValue<int>());
		Assert.Null(_env.Settings.Settings.OrchestrationReach);
	}

	[Fact]
	public async Task An_edit_applies_to_the_next_read_of_the_live_table()
	{
		var table = new OrchestrationReachTable(_env.Settings);   // TC.DOM.40: no cached table (the file round trip is OrchestrationReachTableTests)
		await _env.CallAsync("settings.update", """{"section":"general","baseVersion":1,"patch":{"orchestrationReach":[{"caller":"local","targets":["local","gpt"]}]}}""");

		Assert.Contains(ReachTarget.Gpt, table.Current().Single(r => r.Caller == ModelDomainKind.Local).Targets);
	}
}
