using TessynDesktop.Models;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.Services;

/// <inheritdoc cref="ILocalToolsService" />
/// <remarks>Created by Claude</remarks>
public sealed class LocalToolsService : ILocalToolsService
{
	private readonly ISessionRegistry _registry;
	private readonly IAppSettingsService _appSettings;

	public LocalToolsService(ISessionRegistry registry, IAppSettingsService appSettings)
	{
		_registry    = registry;
		_appSettings = appSettings;
	}

	/// <inheritdoc />
	public LocalToolsDto Get(string directoryId, string? kind = null)
	{
		var isApi     = IsApiKind(kind);
		var directory = _registry.FindDirectoryByNodeId(directoryId) ?? throw new TdcpException(Constants.TreeMutation.DirectoryNotFound);

		lock (_appSettings.SyncRoot)
			return Build(directory, isApi);
	}

	/// <inheritdoc />
	public LocalToolsDto Set(string directoryId, bool enabled, IReadOnlyList<string> nativeTools, bool includeCmxMcp, IReadOnlyList<string> includedMcpServerIds, string? kind = null)
	{
		var isApi     = IsApiKind(kind);
		var directory = _registry.FindDirectoryByNodeId(directoryId) ?? throw new TdcpException(Constants.TreeMutation.DirectoryNotFound);

		foreach (var tool in nativeTools)
		{
			if (!Constants.LocalTools.Catalog.Contains(tool))
				throw new TdcpInvalidParamsException($"{Constants.TreeMutation.UnknownNativeTool}: {tool}");
		}

		LocalToolsDto result;
		lock (_appSettings.SyncRoot)
		{
			var registered = _appSettings.Settings.ExternalMcpServers.Select(s => s.Id).ToHashSet();
			var profile = new LocalToolProfileModel
			{
				Enabled                      = enabled,
				NativeTools                  = [.. nativeTools.Distinct()],
				IncludeCmxMcp                = includeCmxMcp,
				IncludedExternalMcpServerIds = [.. includedMcpServerIds.Where(registered.Contains).Distinct()],
			};

			// FR.34.21: one folder, two selections, each kept apart from the other.
			if (isApi)
				directory.ApiToolProfile = profile;
			else
				directory.LocalToolProfile = profile;

			_appSettings.Save();
			result = Build(directory, isApi);
		}

		_registry.RaiseTreeModified();
		return result;
	}

	/// <summary>Null and <c>local</c> are the local selection, <c>api</c> the API one; anything else is refused.</summary>
	private static bool IsApiKind(string? kind)
	{
		if (string.IsNullOrEmpty(kind) || string.Equals(kind, RemoteProtocol.LocalTools.KindLocal, StringComparison.OrdinalIgnoreCase))
			return false;

		if (string.Equals(kind, RemoteProtocol.LocalTools.KindApi, StringComparison.OrdinalIgnoreCase))
			return true;

		throw new TdcpInvalidParamsException($"{Constants.TreeMutation.UnknownToolsKind}: {kind}");
	}

	/// <summary>The caller holds the settings lock.</summary>
	private LocalToolsDto Build(DirectoryNodeModel directory, bool isApi)
	{
		var servers = _appSettings.Settings.ExternalMcpServers;
		var known   = servers.Select(s => s.Id).ToHashSet();
		var offered = servers.Select(s => new LocalToolsMcpServerDto(s.Id, s.DisplayName)).ToArray();

		if (isApi)
		{
			// No saved selection: everything is offered and the master switch is off, which is "all tools" (FR.34.21).
			var api = directory.ApiToolProfile;
			return api is null
				? new LocalToolsDto(false, [.. Constants.LocalTools.Catalog], true, [.. known], [.. Constants.LocalTools.Catalog], [.. offered])
				: new LocalToolsDto(api.Enabled, [.. api.NativeTools], api.IncludeCmxMcp, [.. api.IncludedExternalMcpServerIds.Where(known.Contains)], [.. Constants.LocalTools.Catalog], [.. offered]);
		}

		var profile = directory.LocalToolProfile;
		return new LocalToolsDto(
			profile?.Enabled ?? true,
			[.. profile?.NativeTools ?? [.. Constants.LocalTools.DefaultNativeTools]],
			profile?.IncludeCmxMcp ?? false,
			[.. (profile?.IncludedExternalMcpServerIds ?? []).Where(known.Contains)],
			[.. Constants.LocalTools.Catalog],
			[.. offered]);
	}
}
