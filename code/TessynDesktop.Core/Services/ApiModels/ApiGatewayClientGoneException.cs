using System;

namespace TessynDesktop.Services.ApiModels;

/// <summary>The client of a gateway request closed its connection (Stop kills the CLI); the provider request must be cancelled.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiGatewayClientGoneException : Exception
{
	public ApiGatewayClientGoneException(Exception inner) : base("The gateway client disconnected.", inner) { }
}
