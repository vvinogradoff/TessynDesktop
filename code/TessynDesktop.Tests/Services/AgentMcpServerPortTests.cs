using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>
/// FR.14.14 / ISSUE.020: the listener port. A port held by another <see cref="HttpListener"/> stands in for a port Windows reserved
/// (reserving one needs elevation). Everything runs in a temp directory; no MCP config file is written to the real data root.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class AgentMcpServerPortTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "cmx-port-tests-" + Guid.NewGuid().ToString("N"));
	private readonly List<HttpListener> _blockers = [];
	private readonly List<AgentMcpServer> _servers = [];

	public AgentMcpServerPortTests() => Directory.CreateDirectory(_dir);

	public void Dispose()
	{
		foreach (var server in _servers)
			server.Stop();
		foreach (var blocker in _blockers)
			blocker.Close();
		try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
	}

	private AppSettingsService NewSettings(int savedPort)
	{
		var settings = new AppSettingsService(_dir);
		settings.Settings.AgentToolsEnabled = true;
		settings.Settings.AgentMcpPort      = savedPort;
		return settings;
	}

	private AgentMcpServer NewServer(AppSettingsService settings, Func<IEnumerable<int>>? newPorts = null)
	{
		var server = new AgentMcpServer(
			settings,
			new Lazy<ISessionTurnService>(() => new FakeTurnService()),
			new Lazy<ISchedulerService>(() => new RecordingScheduler()),
			new FakeSessionRegistry(),
			new RecordingSessionFileService(),
			modelService: null!,
			tdcpServer: new TdcpServer(null!, null!, "tdcp-test-token"),
			configMerger: null!,
			new FakeTelegramBridge(),
			new FakeNotificationService(),
			new FakeDirectoryLabelService(),
			new AttentionTestEnv().Service,
			new TagTestEnv().Service,
			newPortSource: newPorts);
		_servers.Add(server);
		return server;
	}

	/// <summary>A port in the test range that is free for an HttpListener, held by nobody afterwards.</summary>
	private static int FreePort()
	{
		for (var port = Random.Shared.Next(20000, 40000); ; port++)
		{
			using var probe = new HttpListener();
			probe.Prefixes.Add($"http://127.0.0.1:{port}/");
			try { probe.Start(); }
			catch (HttpListenerException) { continue; }
			return port;
		}
	}

	private int Hold()
	{
		var port    = FreePort();
		var blocker = new HttpListener();
		blocker.Prefixes.Add($"http://127.0.0.1:{port}/");
		blocker.Start();
		_blockers.Add(blocker);
		return port;
	}

	private DaemonDiscoveryFile NewDiscovery(out string path)
	{
		path = Path.Combine(_dir, "daemon.json");
		var tokens = new TdcpTokenStore(Path.Combine(_dir, "tdcp-token.dat"));
		tokens.Save("t");
		return new DaemonDiscoveryFile(new DaemonRunInfo(), tokens, path);
	}

	[Fact]
	public void Saved_port_held_by_another_listener_falls_back_saves_the_new_port_and_publishes_it()
	{
		var held     = Hold();
		var settings = NewSettings(held);
		var server   = NewServer(settings);

		server.Start();

		Assert.NotEqual(0, server.Port);
		Assert.NotEqual(held, server.Port);
		Assert.Equal(server.Port, settings.Settings.AgentMcpPort);

		var discovery = NewDiscovery(out var path);
		discovery.Publish(server.Port);
		Assert.Contains($":{server.Port}/", JsonNode.Parse(File.ReadAllText(path))!["endpoint"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void Saved_port_that_is_free_is_kept()
	{
		var port     = FreePort();
		var settings = NewSettings(port);
		var server   = NewServer(settings);

		server.Start();

		Assert.Equal(port, server.Port);
		Assert.Equal(port, settings.Settings.AgentMcpPort);
	}

	[Fact]
	public void No_saved_port_chooses_a_port_below_the_dynamic_range_and_saves_it()
	{
		var settings = NewSettings(0);
		var server   = NewServer(settings);

		server.Start();

		Assert.InRange(server.Port, Constants.Agent.NewPortRangeStart, Constants.Agent.DynamicPortRangeStart - 1);
		Assert.Equal(server.Port, settings.Settings.AgentMcpPort);
	}

	[Fact]
	public void Fallback_after_a_failed_saved_port_also_picks_below_the_dynamic_range()
	{
		var settings = NewSettings(Hold());
		var server   = NewServer(settings);

		server.Start();

		Assert.InRange(server.Port, Constants.Agent.NewPortRangeStart, Constants.Agent.DynamicPortRangeStart - 1);
	}

	[Fact]
	public void A_saved_port_in_the_dynamic_range_that_still_opens_is_kept()
	{
		// FR.14.14: a saved port that opens is kept whatever its range.
		var port = 0;
		for (var candidate = 52000; candidate < 60000 && port == 0; candidate++)
		{
			using var probe = new HttpListener();
			probe.Prefixes.Add($"http://127.0.0.1:{candidate}/");
			try { probe.Start(); port = candidate; }
			catch (HttpListenerException) { /* reserved or taken */ }
		}
		Assert.NotEqual(0, port);
		var settings = NewSettings(port);
		var server   = NewServer(settings);

		server.Start();

		Assert.Equal(port, server.Port);
	}

	[Fact]
	public void No_port_opens_leaves_port_zero_removes_an_old_daemon_json_and_agent_configs_have_no_cmx()
	{
		var held1    = Hold();
		var held2    = Hold();
		var held3    = Hold();
		var settings = NewSettings(held1);
		var server   = NewServer(settings, () => [held2, held3]);

		var discovery = NewDiscovery(out var path);
		discovery.Write(held1); // an earlier run left it
		Assert.True(File.Exists(path));

		server.Start();
		discovery.Publish(server.Port);

		Assert.Equal(0, server.Port);
		Assert.False(File.Exists(path));
		Assert.Equal(held1, settings.Settings.AgentMcpPort); // the preferred port is not overwritten
		Assert.Null(server.EnsureConfigFileAsync("node", "token").GetAwaiter().GetResult());
		Assert.Null(server.EnsureConfigFileAsync("node", "token", includeCmx: true, []).GetAwaiter().GetResult());
	}

	[Fact]
	public void Fallback_tries_a_limited_number_of_ports()
	{
		var taken    = Hold();
		var settings = NewSettings(taken);
		var produced = 0;
		IEnumerable<int> Endless()
		{
			while (true)
			{
				produced++;
				yield return taken;
			}
		}
		var server = NewServer(settings, Endless);

		server.Start();

		Assert.Equal(0, server.Port);
		Assert.True(produced <= Constants.Agent.PortFallbackAttempts + 1, $"pulled {produced} candidates");
	}
}
