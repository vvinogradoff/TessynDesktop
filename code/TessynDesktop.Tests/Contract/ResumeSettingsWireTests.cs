using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Contract;

/// <summary>
/// FR.36.7 on the wire and in the settings file (TC.RCV.43, TC.RCV.44; tdcp-spec 10.A17): <c>settings.general</c> carries <c>resumeInterruptedTurns</c>,
/// <c>resumeMaxAgeHours</c> and <c>resumeMaxAttempts</c> (the golden files <c>settings.get.general*.json</c> hold the shape); a patch changes them; a value out of
/// range is <c>-32602</c> naming the member and changes nothing; the relay does not serve the settings methods (loopback only); the values round-trip through
/// appsettings.json and a file without them loads the defaults.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ResumeSettingsWireTests : IAsyncLifetime
{
	private readonly CodexWireEnv _env = new();

	public Task InitializeAsync() => Task.CompletedTask;

	public async Task DisposeAsync() => await _env.DisposeAsync();

	private async Task<JsonNode> ValuesAsync() => (await _env.CallAsync("settings.get", """{"section":"general"}"""))["values"]!;

	[Fact]
	public void The_model_defaults_are_on_24_hours_and_one_attempt()
	{
		var settings = new AppSettingsModel();

		Assert.True(settings.ResumeInterruptedTurns);
		Assert.Equal(24, settings.ResumeMaxAgeHours);
		Assert.Equal(1, settings.ResumeMaxAttempts);
	}

	[Fact]
	public async Task A_fresh_settings_file_answers_the_defaults()
	{
		var values = await ValuesAsync();

		Assert.True((bool)values["resumeInterruptedTurns"]!);
		Assert.Equal(24, (int)values["resumeMaxAgeHours"]!);
		Assert.Equal(1, (int)values["resumeMaxAttempts"]!);
	}

	[Fact]
	public async Task A_patch_changes_the_three_members_and_they_are_answered_on_the_next_read()
	{
		await _env.CallAsync("settings.update", """{"section":"general","baseVersion":1,"patch":{"resumeInterruptedTurns":false,"resumeMaxAgeHours":48,"resumeMaxAttempts":3}}""");
		var values = await ValuesAsync();

		Assert.False((bool)values["resumeInterruptedTurns"]!);
		Assert.Equal(48, (int)values["resumeMaxAgeHours"]!);
		Assert.Equal(3, (int)values["resumeMaxAttempts"]!);
		Assert.False(_env.Settings.Settings.ResumeInterruptedTurns);
		Assert.Equal(48, _env.Settings.Settings.ResumeMaxAgeHours);
		Assert.Equal(3, _env.Settings.Settings.ResumeMaxAttempts);
	}

	[Fact]
	public async Task A_patch_of_one_member_leaves_the_others_alone()
	{
		await _env.CallAsync("settings.update", """{"section":"general","baseVersion":1,"patch":{"resumeMaxAgeHours":96}}""");

		Assert.True(_env.Settings.Settings.ResumeInterruptedTurns);
		Assert.Equal(96, _env.Settings.Settings.ResumeMaxAgeHours);
		Assert.Equal(1, _env.Settings.Settings.ResumeMaxAttempts);
	}

	[Theory]
	[InlineData("""{"resumeMaxAgeHours":0}""", "ResumeMaxAgeHours")]
	[InlineData("""{"resumeMaxAgeHours":721}""", "ResumeMaxAgeHours")]
	[InlineData("""{"resumeMaxAgeHours":-5}""", "ResumeMaxAgeHours")]
	[InlineData("""{"resumeMaxAttempts":0}""", "ResumeMaxAttempts")]
	[InlineData("""{"resumeMaxAttempts":6}""", "ResumeMaxAttempts")]
	[InlineData("""{"resumeInterruptedTurns":false,"resumeMaxAttempts":6}""", "ResumeMaxAttempts")]   // one bad member rejects the whole patch
	public async Task A_value_out_of_range_is_invalid_params_naming_the_member_and_changes_nothing(string patch, string member)
	{
		var response = await _env.CallRawAsync("settings.update", $$"""{"section":"general","baseVersion":1,"patch":{{patch}}}""");

		Assert.Equal(-32602, response["error"]!["code"]!.GetValue<int>());
		Assert.Contains($"'{member}'", response["error"]!["message"]!.GetValue<string>());
		Assert.True(_env.Settings.Settings.ResumeInterruptedTurns);
		Assert.Equal(24, _env.Settings.Settings.ResumeMaxAgeHours);
		Assert.Equal(1, _env.Settings.Settings.ResumeMaxAttempts);
	}

	[Theory]
	[InlineData(1, 1)]
	[InlineData(720, 5)]
	public async Task The_limits_themselves_are_accepted(int hours, int attempts)
	{
		await _env.CallAsync("settings.update", "{\"section\":\"general\",\"baseVersion\":1,\"patch\":{\"resumeMaxAgeHours\":" + hours + ",\"resumeMaxAttempts\":" + attempts + "}}");

		Assert.Equal(hours, _env.Settings.Settings.ResumeMaxAgeHours);
		Assert.Equal(attempts, _env.Settings.Settings.ResumeMaxAttempts);
	}

	[Fact]
	public async Task The_relay_does_not_serve_the_settings_methods_so_the_members_cannot_be_edited_remotely()
	{
		var response = await _env.CallRawAsync("settings.update",
			"""{"section":"general","baseVersion":1,"patch":{"resumeInterruptedTurns":false}}""", TdcpTransport.Relay);

		Assert.Equal(-32601, response["error"]!["code"]!.GetValue<int>());
		Assert.True(_env.Settings.Settings.ResumeInterruptedTurns);
	}

	[Fact]
	public async Task A_patch_that_ignores_the_new_members_still_works_like_an_older_clients()
	{
		await _env.CallAsync("settings.update", """{"section":"general","baseVersion":1,"patch":{"httpsProxy":"http://127.0.0.1:9"}}""");

		Assert.Equal("http://127.0.0.1:9", _env.Settings.Settings.HttpsProxy);
		Assert.True(_env.Settings.Settings.ResumeInterruptedTurns);
		Assert.Equal(24, _env.Settings.Settings.ResumeMaxAgeHours);
	}

	[Fact]
	public void The_values_round_trip_through_appsettings_json_and_a_file_without_them_loads_the_defaults()
	{
		var dir = Path.Combine(Path.GetTempPath(), "tessyn-resume-settings-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		try
		{
			var first = new AppSettingsService(dir);
			first.Settings.ResumeInterruptedTurns = false;
			first.Settings.ResumeMaxAgeHours = 72;
			first.Settings.ResumeMaxAttempts = 4;
			first.Save();

			var second = new AppSettingsService(dir);
			second.Load();
			Assert.False(second.Settings.ResumeInterruptedTurns);
			Assert.Equal(72, second.Settings.ResumeMaxAgeHours);
			Assert.Equal(4, second.Settings.ResumeMaxAttempts);

			// A file written before FR.36 has none of the members: the defaults load.
			File.WriteAllText(Path.Combine(dir, Constants.SettingsFileName), "{}");
			var old = new AppSettingsService(dir);
			old.Load();
			Assert.True(old.Settings.ResumeInterruptedTurns);
			Assert.Equal(24, old.Settings.ResumeMaxAgeHours);
			Assert.Equal(1, old.Settings.ResumeMaxAttempts);
		}
		finally
		{
			Directory.Delete(dir, recursive: true);
		}
	}
}
