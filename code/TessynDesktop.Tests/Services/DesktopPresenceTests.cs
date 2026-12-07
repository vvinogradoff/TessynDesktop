using System;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>Who is away: the combinations of connected and reporting desktop clients.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class DesktopPresenceTests
{
	private readonly ClientPresenceRegistry _registry = new();

	[Fact]
	public void NoClientConnected_TheUserIsAway()
	{
		Assert.True(_registry.IsDesktopAway);
	}

	[Fact]
	public void AReportWithoutAnOpenStream_DoesNotCount()
	{
		_registry.SetDesktopAway("wpf", away: false);

		Assert.True(_registry.IsDesktopAway);
	}

	[Fact]
	public void ConnectedAndReportedPresent_TheUserIsPresent()
	{
		using var stream = _registry.OpenStream("wpf");
		_registry.SetDesktopAway("wpf", away: false);

		Assert.False(_registry.IsDesktopAway);
	}

	[Fact]
	public void ConnectedAndReportedAway_TheUserIsAway()
	{
		using var stream = _registry.OpenStream("wpf");
		_registry.SetDesktopAway("wpf", away: true);

		Assert.True(_registry.IsDesktopAway);
	}

	[Fact]
	public void AConnectedClientThatNeverReported_IsNotPresent()
	{
		using var stream = _registry.OpenStream("other");

		Assert.True(_registry.IsDesktopAway);
	}

	[Fact]
	public void OnePresentClientAmongAwayOnes_MakesTheUserPresent()
	{
		using var first = _registry.OpenStream("wpf-1");
		using var second = _registry.OpenStream("wpf-2");
		_registry.SetDesktopAway("wpf-1", away: true);
		_registry.SetDesktopAway("wpf-2", away: false);

		Assert.False(_registry.IsDesktopAway);

		_registry.SetDesktopAway("wpf-2", away: true);

		Assert.True(_registry.IsDesktopAway);
	}

	[Fact]
	public void ThePresentClientDisconnecting_LeavesTheUserAway()
	{
		using var away = _registry.OpenStream("wpf-1");
		_registry.SetDesktopAway("wpf-1", away: true);
		var present = _registry.OpenStream("wpf-2");
		_registry.SetDesktopAway("wpf-2", away: false);
		Assert.False(_registry.IsDesktopAway);

		present.Dispose();

		Assert.True(_registry.IsDesktopAway);
	}

	[Fact]
	public void AReconnectedClient_MustReportAgain()
	{
		var first = _registry.OpenStream("wpf");
		_registry.SetDesktopAway("wpf", away: false);
		first.Dispose();

		using var second = _registry.OpenStream("wpf");

		Assert.True(_registry.IsDesktopAway);

		_registry.SetDesktopAway("wpf", away: false);

		Assert.False(_registry.IsDesktopAway);
	}

	[Fact]
	public void AClientReconnectingWhileTheOldStreamIsStillOpen_KeepsItsReport()
	{
		var old = _registry.OpenStream("wpf");
		_registry.SetDesktopAway("wpf", away: false);
		using var fresh = _registry.OpenStream("wpf");

		old.Dispose();

		Assert.False(_registry.IsDesktopAway);
	}

	[Fact]
	public void TheTableIsBounded()
	{
		for (var i = 0; i < Constants.Composer.MaxPresenceClients; i++)
			_registry.SetDesktopAway("c" + i, away: true);

		Assert.Throws<InvalidOperationException>(() => _registry.SetDesktopAway("one-more", away: true));
	}
}
