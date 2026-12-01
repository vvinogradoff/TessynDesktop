using TessynDesktop.Models.Remote;

namespace TessynDesktop.Services;

/// <summary>The Local Tool Profile of a directory (FR.12.21) for <c>localTools.get</c> and <c>localTools.set</c> (P1.J1).</summary>
/// <remarks>
/// A directory keeps two selections (FR.34.21): the local one for Ollama models (<see cref="RemoteProtocol.LocalTools.KindLocal"/>, the default when
/// <c>kind</c> is absent) and the API one (<see cref="RemoteProtocol.LocalTools.KindApi"/>). Created by Claude.
/// </remarks>
public interface ILocalToolsService
{
	/// <summary>
	/// The directory's selection of the kind (null = local) and the selectable tools. With none stored, a local selection is the default lean profile;
	/// an API selection is all tools with the master switch off (FR.34.21). Throws <see cref="TdcpException"/> for an unknown directory and
	/// <see cref="TdcpInvalidParamsException"/> for an unknown kind.
	/// </summary>
	LocalToolsDto Get(string directoryId, string? kind = null);

	/// <summary>
	/// Stores the selection of the kind, saves, and raises a tree change. Unknown native tool names are refused (<see cref="TdcpInvalidParamsException"/>);
	/// MCP server ids that are no longer registered are dropped, as the desktop's checklist does. Answers like <see cref="Get"/>.
	/// </summary>
	LocalToolsDto Set(string directoryId, bool enabled, IReadOnlyList<string> nativeTools, bool includeCmxMcp, IReadOnlyList<string> includedMcpServerIds, string? kind = null);
}
