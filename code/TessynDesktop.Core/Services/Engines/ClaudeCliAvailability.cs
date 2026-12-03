using System;

namespace TessynDesktop.Services;

/// <inheritdoc cref="IClaudeCliAvailability" />
/// <remarks>Created by Claude</remarks>
public sealed class ClaudeCliAvailability : IClaudeCliAvailability
{
	private readonly IAppSettingsService _appSettings;
	private readonly ClaudeCliLocator _locator;
	private readonly TimeProvider _time;
	private readonly object _gate = new();
	private string? _probedPath;
	private DateTimeOffset _probedAt;
	private bool _found;

	public ClaudeCliAvailability(IAppSettingsService appSettings, ClaudeCliLocator? locator = null, TimeProvider? time = null)
	{
		_appSettings = appSettings;
		_locator     = locator ?? new ClaudeCliLocator();
		_time        = time ?? TimeProvider.System;
	}

	/// <inheritdoc />
	public bool IsAvailable()
	{
		string configured;
		lock (_appSettings.SyncRoot)
			configured = _appSettings.Settings.ClaudePath ?? string.Empty;

		var now = _time.GetUtcNow();
		lock (_gate)
		{
			if (_probedPath == configured && now - _probedAt < TimeSpan.FromSeconds(Constants.ClaudeCli.ProbeCacheSeconds))
				return _found;

			_found      = _locator.Locate(configured) != null;
			_probedPath = configured;
			_probedAt   = now;
			return _found;
		}
	}
}
