using System.Text;

namespace TessynDesktop.WPF.Services;

/// <summary>
/// The key dialog (FR.34.7): a key name and a masked value. <see cref="NameReadOnly"/> fixes the name (Replace value…). <see cref="ValidateName"/> returns an error text to keep
/// the dialog open, or null (the value is checked by the dialog itself).
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed record KeyDialogRequest(string Title, string Prompt, string InitialName, bool NameReadOnly = false, string ConfirmText = Constants.DialogTexts.Ok, Func<string, string?>? ValidateName = null);

/// <summary>What a key dialog answered. The value is a secret: it is never printed, and the caller drops it as soon as it is sent.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record KeyDialogResult(string Name, string Value)
{
	private bool PrintMembers(StringBuilder builder)
	{
		builder.Append("Name = ").Append(Name);
		return true;
	}
}
