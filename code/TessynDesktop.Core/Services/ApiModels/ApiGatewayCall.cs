using System.Collections.Generic;
using TessynDesktop.Models;

namespace TessynDesktop.Services.ApiModels;

/// <summary>One request through the gateway code path: a CLI request or a Test probe.</summary>
/// <param name="Model">The definition (possibly unsaved, for Test).</param>
/// <param name="Key">The provider key. Never logged.</param>
/// <param name="Operation">Messages or count_tokens.</param>
/// <param name="Query">The query string as received, with the leading '?', or empty.</param>
/// <param name="Body">The request body bytes.</param>
/// <param name="Headers">The client's headers (name, value), unfiltered.</param>
/// <param name="NodeId">The session node of the gateway token; null for the Test button (FR.34.34, FR.34.35 apply only to a session).</param>
/// <remarks>Created by Claude</remarks>
public sealed record ApiGatewayCall(
	ApiModelDefinition Model,
	string Key,
	ApiGatewayOperation Operation,
	string Query,
	byte[] Body,
	IReadOnlyList<KeyValuePair<string, string>> Headers,
	string? NodeId = null);
