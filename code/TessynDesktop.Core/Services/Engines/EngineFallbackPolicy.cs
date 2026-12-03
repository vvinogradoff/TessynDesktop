using System;
using System.Linq;
using TessynDesktop.Codex;

namespace TessynDesktop.Services;

/// <inheritdoc cref="IEngineFallbackPolicy" />
/// <remarks>Created by Claude</remarks>
public sealed class EngineFallbackPolicy : IEngineFallbackPolicy
{
	private readonly IClaudeCliAvailability _claude;
	private readonly IAppSettingsService _appSettings;
	private readonly ISessionModelCatalog _catalog;
	private readonly CodexExecutableLocator _codexLocator;

	/// <remarks>Codex is found by the locator itself (the rule of <see cref="SessionEngineAvailability"/>), not through the engine list, which would make the model settings and the engines depend on each other.</remarks>
	public EngineFallbackPolicy(IClaudeCliAvailability claude, IAppSettingsService appSettings, ISessionModelCatalog catalog, CodexExecutableLocator? codexLocator = null)
	{
		_claude       = claude;
		_appSettings  = appSettings;
		_catalog      = catalog;
		_codexLocator = codexLocator ?? new CodexExecutableLocator();
	}

	/// <inheritdoc />
	public EngineFallbackModel Get()
	{
		if (_claude.IsAvailable())
			return EngineFallbackModel.Normal;

		string? codexPath;
		lock (_appSettings.SyncRoot)
			codexPath = string.IsNullOrWhiteSpace(_appSettings.Settings.CodexPath) ? null : _appSettings.Settings.CodexPath.Trim();

		if (!_codexLocator.Locate(codexPath).Found)
			return new EngineFallbackModel(EngineFallbackMode.NoEngine);

		var gpt = _catalog.GetModels().Where(m => string.Equals(m.EngineId, Constants.SessionEngines.Codex, StringComparison.OrdinalIgnoreCase)).ToList();
		var defaultModel = gpt.FirstOrDefault(m => m.IsDefault) ?? gpt.FirstOrDefault();
		return defaultModel == null
			? new EngineFallbackModel(EngineFallbackMode.NeedsCodexSignIn)
			: new EngineFallbackModel(EngineFallbackMode.CodexDefault, defaultModel.Id);
	}
}
