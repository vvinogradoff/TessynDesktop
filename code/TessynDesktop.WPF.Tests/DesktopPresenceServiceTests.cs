using Microsoft.Extensions.Logging.Abstractions;
using TessynDesktop.Client;
using TessynDesktop.WPF.Services;
using TessynDesktop.WPF.State;
using TessynDesktop.WPF.Tests.Fakes;

namespace TessynDesktop.WPF.Tests;

/// <summary>The screensaver state reaches the daemon: on connect, on reconnect, and when the cover goes up or down (not for a slideshow step).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class DesktopPresenceServiceTests : IDisposable
{
	private sealed class FakeImages : IScreensaverImages
	{
		public IReadOnlyList<string> List(string directory) => ["a.png", "b.png"];
	}

	private static readonly DateTime T0 = new(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc);

	private readonly ClientSettingsStore _store = new(new MemoryClientState(), NullLogger<ClientSettingsStore>.Instance);
	private readonly ScreensaverController _screensaver;
	private readonly FakeTessynClient _client = new();
	private readonly DesktopPresenceService _service;

	public DesktopPresenceServiceTests()
	{
		_store.Update<ScreensaverSettings>(s =>
		{
			s.Directory = @"D:\pics";
			s.TimeoutSeconds = 60;
			s.SlideshowIntervalSeconds = 10;
		});
		_screensaver = new ScreensaverController(_store, new FakeImages(), T0);
		_service = new DesktopPresenceService(_client, _screensaver, NullLogger<DesktopPresenceService>.Instance);
	}

	public void Dispose() => _service.Dispose();

	private async Task<List<bool>> ReportsAsync()
	{
		await _service.WhenIdleAsync();
		lock (_client.PresenceReports)
			return [.. _client.PresenceReports];
	}

	[Fact]
	public async Task OnAttach_ThePresentStateIsReported()
	{
		_service.Attach();

		Assert.Equal([false], await ReportsAsync());
	}

	[Fact]
	public async Task OnAttachWhileTheScreensaverIsUp_AwayIsReported()
	{
		_screensaver.Tick(T0.AddSeconds(60));

		_service.Attach();

		Assert.Equal([true], await ReportsAsync());
	}

	[Fact]
	public async Task TheCoverGoingUpAndDown_IsReportedOnce_AndASlideshowStepIsNot()
	{
		_service.Attach();
		await _service.WhenIdleAsync();

		_screensaver.Tick(T0.AddSeconds(60));
		await _service.WhenIdleAsync();
		_screensaver.Tick(T0.AddSeconds(71));   // the next image: Changed again, but still away
		await _service.WhenIdleAsync();
		_screensaver.NoteInput(T0.AddSeconds(80));

		Assert.Equal([false, true, false], await ReportsAsync());
	}

	[Fact]
	public async Task EveryReconnect_ReportsTheCurrentStateAgain()
	{
		_service.Attach();
		await _service.WhenIdleAsync();
		_screensaver.Tick(T0.AddSeconds(60));
		await _service.WhenIdleAsync();

		_client.SetState(TessynClientState.Reconnecting);
		_client.SetState(TessynClientState.Connected);

		Assert.Equal([false, true, true], await ReportsAsync());
	}

	[Fact]
	public async Task AfterDispose_NothingIsReported()
	{
		_service.Attach();
		await _service.WhenIdleAsync();
		_service.Dispose();

		_screensaver.Tick(T0.AddSeconds(60));
		_client.SetState(TessynClientState.Connected);

		Assert.Equal([false], await ReportsAsync());
	}
}
