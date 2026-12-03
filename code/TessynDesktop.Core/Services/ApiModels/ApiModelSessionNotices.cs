using System;
using Serilog;

namespace TessynDesktop.Services.ApiModels;

/// <summary>Gateway notices as SYSTEM entries of the session file (FR.34.34, FR.34.35); the same path as the <c>[Log: …]</c> entries.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiModelSessionNotices : IApiModelSessionNotices
{
	private static readonly ILogger _log = Log.ForContext<ApiModelSessionNotices>();

	private readonly ISessionRegistry _sessions;
	private readonly ISessionFileService _files;

	public ApiModelSessionNotices(ISessionRegistry sessions, ISessionFileService files)
	{
		_sessions = sessions;
		_files = files;
	}

	public void Post(string nodeId, string text)
	{
		try
		{
			var node = _sessions.FindModelByNodeId(nodeId);
			if (node == null)
			{
				_log.Debug("ApiGateway notice: node {NodeId} not found", nodeId);
				return;
			}

			_files.AppendMessage(node.FileName, Constants.SessionFile.RoleSystem, text);
		}
		catch (Exception ex)
		{
			_log.Warning(ex, "ApiGateway notice: could not write to node {NodeId}", nodeId);
		}
	}
}
