using System;

namespace TessynDesktop.Services.ApiModels;

/// <summary>A definition broke a rule of FR.34.2. <see cref="Member"/> names the member (for example <c>DisplayName</c>); the message is for the User.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiModelValidationException : Exception
{
	public string Member { get; }

	public ApiModelValidationException(string member, string message) : base(message)
	{
		Member = member;
	}
}
