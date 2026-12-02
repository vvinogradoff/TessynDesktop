using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TessynDesktop.Client;
using TessynDesktop.Models;
using TessynDesktop.Services.ApiModels;
using TessynDesktop.WPF.Services;

namespace TessynDesktop.WPF.ViewModels;

/// <summary>State and commands of one modal dialog; <see cref="Outcome"/> completes when the user answers. Contains no WPF types.</summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class DialogViewModel : ObservableObject
{
	private readonly TaskCompletionSource<DialogOutcome> _outcome = new(TaskCreationOptions.RunContinuationsAsynchronously);

	[ObservableProperty]
	private string _inputText = string.Empty;

	/// <summary>The masked value of a key dialog (FR.34.7). Write-only: cleared as soon as the dialog is answered.</summary>
	[ObservableProperty]
	private string _secretText = string.Empty;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	private string? _error;

	public DialogViewModel(DialogKind kind, string title, string message, string confirmText, string cancelText)
	{
		Kind = kind;
		Title = title;
		Message = message;
		ConfirmText = confirmText;
		CancelText = cancelText;
	}

	public DialogKind Kind { get; }

	public string Title { get; }

	public string Message { get; }

	public string ConfirmText { get; }

	public string CancelText { get; }

	/// <summary>A destructive question: Cancel, not Confirm, answers on Enter.</summary>
	public bool IsDestructive { get; init; }

	public IReadOnlyList<DialogChoice> Choices { get; init; } = [];

	/// <summary>Returns an error text to keep an input dialog open, or null to accept the text.</summary>
	public Func<string, string?>? Validate { get; init; }

	/// <summary>A key dialog whose name is fixed (Replace value…).</summary>
	public bool NameReadOnly { get; init; }

	public bool IsConfirm => Kind == DialogKind.Confirm;

	public bool IsInput => Kind == DialogKind.Input;

	/// <summary>FR.34.7: a key name and a masked value.</summary>
	public bool IsKey => Kind == DialogKind.Key;

	/// <summary>The dialogs with a text box for <see cref="InputText"/>: an input dialog, and the name of a key dialog.</summary>
	public bool HasTextBox => IsInput || IsKey;

	public bool NameIsEditable => !NameReadOnly;

	public bool IsChoice => Kind == DialogKind.Choice;

	/// <summary>The margin inside the window: a choice dialog gets generous left and right margins around its full-width buttons.</summary>
	public string DialogMargin => IsChoice ? "44,24,44,22" : "20,18,20,16";

	public bool HasError => !string.IsNullOrEmpty(Error);

	public Task<DialogOutcome> Outcome => _outcome.Task;

	[RelayCommand]
	private void Accept()
	{
		if (IsInput)
		{
			var error = Validate?.Invoke(InputText);
			if (error != null)
			{
				Error = error;
				return;
			}
		}

		if (IsKey)
		{
			var name = InputText.Trim();
			var value = ApiKeyRules.NormalizeValue(SecretText);
			var error = (NameReadOnly ? null : Validate?.Invoke(name))
				?? (ApiKeyRules.IsValidValue(value) ? null : ApiModelRuleConstants.KeyValueInvalidMessage);
			if (error != null)
			{
				Error = error;
				return;
			}

			SecretText = string.Empty;
			_outcome.TrySetResult(new DialogOutcome(true, name, Secret: value));
			return;
		}

		_outcome.TrySetResult(new DialogOutcome(true, IsInput ? InputText : null));
	}

	[RelayCommand]
	private void Choose(DialogChoice choice) => _outcome.TrySetResult(new DialogOutcome(true, ChoiceId: choice.Id));

	[RelayCommand]
	private void Cancel() => _outcome.TrySetResult(new DialogOutcome(false));

	partial void OnInputTextChanged(string value) => Error = null;

	partial void OnSecretTextChanged(string value) => Error = null;
}
