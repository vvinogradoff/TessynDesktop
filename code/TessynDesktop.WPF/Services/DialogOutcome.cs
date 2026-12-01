using System.Text;

namespace TessynDesktop.WPF.Services;

/// <summary>
/// How a dialog ended: <see cref="Accepted"/> false = cancelled or closed. <see cref="Secret"/> is the masked value of a key dialog (FR.34.7); it is never printed.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed record DialogOutcome(bool Accepted, string? Text = null, string? ChoiceId = null, string? Secret = null)
{
	/// <summary>A record prints its members; the secret must not reach a log line or a failure message.</summary>
	private bool PrintMembers(StringBuilder builder)
	{
		builder.Append("Accepted = ").Append(Accepted).Append(", Text = ").Append(Text).Append(", ChoiceId = ").Append(ChoiceId);
		return true;
	}
}
