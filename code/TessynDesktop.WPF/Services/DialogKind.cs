namespace TessynDesktop.WPF.Services;

/// <summary>The shape of a dialog.</summary>
/// <remarks>Created by Claude</remarks>
public enum DialogKind
{
	Confirm,
	Input,
	Choice,

	/// <summary>FR.34.7: a key name and a masked key value.</summary>
	Key,
}
