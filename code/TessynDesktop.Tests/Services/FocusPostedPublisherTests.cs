using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>The daemon side of Web Push: <c>attention.posted</c> follows new Focus items only, over a real <see cref="AttentionService"/>.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class FocusPostedPublisherTests : IDisposable
{
	private readonly AttentionTestEnv _env = new();
	private readonly FakeSessionRegistry _registry = new();
	private readonly RemoteEventBus _bus = new();
	private readonly List<RemoteNotification> _published = [];
	private readonly ClientPresenceRegistry _presence = new();
	private readonly FocusPostedPublisher _publisher;
	private readonly SessionNodeModel _node = AttentionTestEnv.Node("n1");

	public FocusPostedPublisherTests()
	{
		_registry.AddNode(_node);
		_bus.Published += n => { lock (_published) _published.Add(n); };
		_publisher = new FocusPostedPublisher(_env.Service, _registry, _bus, _presence);
		_publisher.Start();
	}

	public void Dispose()
	{
		_publisher.Dispose();
		_bus.Dispose();
		_env.Dispose();
	}

	private IReadOnlyList<AttentionPostOutcomeModel> Post(string title, AttentionKind kind = AttentionKind.Ask, string? key = null) =>
		_env.Service.Post(_node, [AttentionTestEnv.Req(title, kind, key, body: "secret body C:\\private\\path")]);

	private List<RemoteNotification> Posted()
	{
		lock (_published)
			return _published.Where(n => n.Method == RemoteProtocol.Events.AttentionPosted).ToList();
	}

	[Fact]
	public void ANewItem_PublishesItsIdentityAndNoBody()
	{
		var item = Post("Needs a decision", AttentionKind.Critical).Single().Item;

		var raw = JsonSerializer.Serialize(Assert.Single(Posted()).Params);
		Assert.Contains("n1", raw);
		Assert.Contains(item.Id, raw);
		Assert.Contains("critical", raw);
		Assert.Contains("Needs a decision", raw);
		Assert.Contains("Session-n1", raw);
		Assert.DoesNotContain("secret", raw);
		Assert.DoesNotContain("private", raw);
	}

	private bool DesktopAwayOf(RemoteNotification notification) => notification.Params["desktopAway"]!.GetValue<bool>();

	[Fact]
	public void WithNoDesktopClientConnected_TheItemIsStampedAway()
	{
		Post("t");

		Assert.True(DesktopAwayOf(Assert.Single(Posted())));
	}

	[Fact]
	public void WhileAClientReportsPresent_TheItemIsStampedPresent()
	{
		using var stream = _presence.OpenStream("wpf");
		_presence.SetDesktopAway("wpf", away: false);

		Post("t");

		Assert.False(DesktopAwayOf(Assert.Single(Posted())));
	}

	[Fact]
	public void TheStampFollowsThePresenceAtTheMomentOfPosting()
	{
		using var stream = _presence.OpenStream("wpf");
		_presence.SetDesktopAway("wpf", away: true);
		Post("first");
		_presence.SetDesktopAway("wpf", away: false);
		Post("second");
		_presence.SetDesktopAway("wpf", away: true);

		var posted = Posted();

		Assert.Equal([true, false], posted.Select(DesktopAwayOf));
	}

	[Fact]
	public void AnUpdateOfAnOpenItem_PublishesNothing()
	{
		Post("t", key: "k");
		Post("t changed", key: "k");

		Assert.Single(Posted());
	}

	[Fact]
	public void AResolveAndADismissal_PublishNothing()
	{
		var first  = Post("a").Single().Item;
		var second = Post("b").Single().Item;
		Assert.Equal(2, Posted().Count);

		_env.Service.ResolveBySession(_node, first.Id, AttentionStatus.Resolved, "done");
		_env.Service.CloseByUser(_node, second.Id);

		Assert.Equal(2, Posted().Count);
	}

	[Fact]
	public void ALongTitle_IsCut()
	{
		Post(new string('x', 190));

		var raw = JsonSerializer.Serialize(Assert.Single(Posted()).Params);
		Assert.Contains(new string('x', Constants.Attention.PushTitleMaxLength), raw);
		Assert.DoesNotContain(new string('x', Constants.Attention.PushTitleMaxLength + 1), raw);
	}
}
