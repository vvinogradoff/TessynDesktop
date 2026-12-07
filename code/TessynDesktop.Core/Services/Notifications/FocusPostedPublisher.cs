using System;
using Serilog;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.Services;

/// <summary>
/// Publishes <c>attention.posted</c> on the remote event bus for every newly created Focus item (listens to <see cref="IAttentionService.ItemsCreated"/>, so
/// never an update of an open item, a resolve or a dismissal). The relay turns it into a Web Push; the payload carries no body and no paths.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class FocusPostedPublisher : IDisposable
{
	private static readonly ILogger _log = Log.ForContext<FocusPostedPublisher>();

	private readonly IAttentionService _attention;
	private readonly ISessionRegistry _registry;
	private readonly IRemoteEventBus _bus;
	private readonly IDesktopPresence _presence;
	private readonly object _gate = new();
	private bool _started;

	public FocusPostedPublisher(IAttentionService attention, ISessionRegistry registry, IRemoteEventBus bus, IDesktopPresence presence)
	{
		_attention = attention;
		_registry  = registry;
		_bus       = bus;
		_presence  = presence;
	}

	/// <summary>Starts listening to the attention service. Safe to call twice.</summary>
	public void Start()
	{
		lock (_gate)
		{
			if (_started)
				return;

			_started = true;
			_attention.ItemsCreated += OnItemsCreated;
		}
	}

	private void OnItemsCreated(object? sender, AttentionItemsCreatedEventArgs e)
	{
		try
		{
			var name = _registry.FindModelByNodeId(e.NodeId)?.Name ?? string.Empty;
			var away = _presence.IsDesktopAway;   // the state at the moment of posting; items posted while present are never pushed later
			foreach (var item in e.Items)
			{
				var title = item.Title.Length > Constants.Attention.PushTitleMaxLength ? item.Title[..Constants.Attention.PushTitleMaxLength] : item.Title;
				_bus.Publish(
					Constants.Remote.Events.AttentionPosted,
					new AttentionPostedPayload(e.NodeId, name, item.Id, item.Number, AttentionFormat.KindName(item.Kind), title, away));
			}
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "FocusPostedPublisher: could not publish the new items of node {NodeId}", e.NodeId);
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (!_started)
				return;

			_started = false;
			_attention.ItemsCreated -= OnItemsCreated;
		}
	}
}
