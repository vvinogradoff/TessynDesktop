using CommunityToolkit.Mvvm.Input;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.ViewModels;

/// <summary>One reference (FR.23.18) on a Focus item: a button that jumps to an entry, previews a file or opens a URL.</summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class FocusRefViewModel
{
	public const string EntryKind = "entry";
	public const string FileKind = "file";
	public const string UrlKind = "url";

	private readonly Action<FocusRefViewModel> _activate;
	private readonly Action<FocusRefViewModel>? _activateSystem;
	private readonly Action<FocusRefViewModel>? _activateExternal;

	public FocusRefViewModel(AttentionRefDto reference, Action<FocusRefViewModel> activate, Action<FocusRefViewModel>? activateSystem = null, Action<FocusRefViewModel>? activateExternal = null)
	{
		Reference = reference;
		_activate = activate;
		_activateSystem = activateSystem;
		_activateExternal = activateExternal;
		Label = LabelOf(reference);
		ToolTip = reference.Kind switch
		{
			EntryKind => "Jump to this place in the output",
			FileKind => (reference.Path ?? reference.Name ?? string.Empty) + "\n" + Constants.OpenDefault.CtrlShiftClickLine,
			UrlKind => (reference.Url ?? string.Empty) + "\n" + Constants.SystemBrowser.CtrlClickLine,
			_ => string.Empty,
		};
	}

	public AttentionRefDto Reference { get; }

	public string Kind => Reference.Kind;

	/// <summary>The posting session's label, or a fallback by kind.</summary>
	public string Label { get; }

	public string ToolTip { get; }

	/// <summary>True for a url reference: only those have the system-browser gesture and menu entry (FR.26.9).</summary>
	public bool IsUrl => Kind == UrlKind;

	/// <summary>True when the reference has a context menu: a url (system browser) or a file (default app).</summary>
	public bool HasMenu => IsUrl || IsFile;

	/// <summary>True for a file reference: only those have the open-in-default-app gesture and menu entry (FR.26.10).</summary>
	public bool IsFile => Kind == FileKind;

	/// <summary>False for a kind this client does not know (it is listed but inert).</summary>
	public bool IsKnown => Kind is EntryKind or FileKind or UrlKind;

	private static string LabelOf(AttentionRefDto reference)
	{
		if (!string.IsNullOrWhiteSpace(reference.Label))
			return reference.Label!;

		return reference.Kind switch
		{
			EntryKind => "Output",
			FileKind => reference.Name ?? reference.Path ?? "File",
			UrlKind => Uri.TryCreate(reference.Url, UriKind.Absolute, out var uri) ? uri.Host : reference.Url ?? "Link",
			_ => reference.Kind,
		};
	}

	[RelayCommand(CanExecute = nameof(IsKnown))]
	private void Open() => _activate(this);

	/// <summary>FR.26.9: Ctrl+click and the "Open in system browser" entry; the system launcher, never the router.</summary>
	[RelayCommand(CanExecute = nameof(IsUrl))]
	private void OpenInSystemBrowser() => _activateSystem?.Invoke(this);

	/// <summary>FR.26.10: Ctrl+Shift+click and the "Open in default app" entry of a file reference; the original in the OS default app, never a preview.</summary>
	[RelayCommand(CanExecute = nameof(IsFile))]
	private void OpenInDefaultApp() => _activateExternal?.Invoke(this);
}
