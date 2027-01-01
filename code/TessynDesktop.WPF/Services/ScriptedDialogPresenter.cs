using Microsoft.Extensions.Logging;
using TessynDesktop.WPF.ViewModels;

namespace TessynDesktop.WPF.Services;

/// <summary>
/// The dialog presenter of <c>--test-window</c> runs: no window opens (a real modal one would wait for a click forever), each dialog is answered from a
/// script and logged. Script entries (repeatable <c>--test-dialog</c>): <c>accept</c>, <c>cancel</c>, <c>text:&lt;value&gt;</c> (accepts an input dialog with that text),
/// <c>choice:&lt;id&gt;</c>, <c>key:&lt;name&gt;=&lt;value&gt;</c> (sets the name and the value of a key dialog and accepts it; the log line names the key, never the value). Once the script is used up, or an entry does not fit the dialog, the dialog is cancelled.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ScriptedDialogPresenter : IDialogPresenter
{
	private readonly Queue<string> _script;
	private readonly ILogger<ScriptedDialogPresenter> _logger;

	public ScriptedDialogPresenter(IEnumerable<string> script, ILogger<ScriptedDialogPresenter> logger)
	{
		_script = new Queue<string>(script);
		_logger = logger;
	}

	public async Task<DialogOutcome> PresentAsync(DialogViewModel dialog)
	{
		string? step;
		lock (_script)
			step = _script.Count > 0 ? _script.Dequeue() : null;

		// FR.36.7, FR.14.18: the message of a Choice dialog (the close guard names the unsaved sections) and of a Confirm dialog (the delete lists the schedules) is part of
		// the line; a Key dialog's is never logged and an Input line stays as it was.
		if (dialog.Kind is DialogKind.Choice or DialogKind.Confirm)
			_logger.LogInformation("Test window: dialog '{Title}' ({Kind}) answered with {Step}; message: {Message}", dialog.Title, dialog.Kind, Loggable(step), dialog.Message);
		else
			_logger.LogInformation("Test window: dialog '{Title}' ({Kind}) answered with {Step}", dialog.Title, dialog.Kind, Loggable(step));
		Apply(dialog, step);
		if (!dialog.Outcome.IsCompleted)
			dialog.CancelCommand.Execute(null);

		return await dialog.Outcome.ConfigureAwait(false);
	}

	/// <summary>The step as logged: a <c>key:</c> entry names the key and never shows the value (FR.34.7, FR.34.26).</summary>
	internal static string Loggable(string? step)
	{
		if (step == null)
			return "cancel (no script left)";
		if (!step.StartsWith(KeyPrefix, StringComparison.OrdinalIgnoreCase))
			return step;

		var (name, _) = SplitKey(step);
		return "key:" + name;
	}

	/// <summary><c>key:&lt;name&gt;=&lt;value&gt;</c>: the name is everything before the first <c>=</c> (a name has none), the value everything after it.</summary>
	private static (string Name, string Value) SplitKey(string step)
	{
		var body = step[KeyPrefix.Length..];
		var equals = body.IndexOf('=');
		return equals < 0 ? (body, string.Empty) : (body[..equals], body[(equals + 1)..]);
	}

	private const string KeyPrefix = "key:";

	private static void Apply(DialogViewModel dialog, string? step)
	{
		if (step == null || step.Equals("cancel", StringComparison.OrdinalIgnoreCase))
			return;

		if (step.Equals("accept", StringComparison.OrdinalIgnoreCase))
		{
			dialog.AcceptCommand.Execute(null);
		}
		else if (step.StartsWith(KeyPrefix, StringComparison.OrdinalIgnoreCase) && dialog.IsKey)
		{
			// The name of a Replace value… dialog is fixed: only the value is taken.
			var (name, value) = SplitKey(step);
			if (!dialog.NameReadOnly)
				dialog.InputText = name;
			dialog.SecretText = value;
			dialog.AcceptCommand.Execute(null);
		}
		else if (step.StartsWith("text:", StringComparison.OrdinalIgnoreCase) && dialog.IsInput)
		{
			dialog.InputText = step["text:".Length..];
			dialog.AcceptCommand.Execute(null);
		}
		else if (step.StartsWith("choice:", StringComparison.OrdinalIgnoreCase) && dialog.IsChoice)
		{
			var choice = dialog.Choices.FirstOrDefault(c => c.Id == step["choice:".Length..]);
			if (choice != null)
				dialog.ChooseCommand.Execute(choice);
		}
	}
}
