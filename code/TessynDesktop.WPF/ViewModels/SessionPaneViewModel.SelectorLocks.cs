using System.ComponentModel;
using TessynDesktop.Models;

namespace TessynDesktop.WPF.ViewModels;

/// <summary>
/// FR.11.16: when the model, effort and profile selectors and the Tools control can be changed. (a) The profile selector is disabled for an API or local
/// (Ollama) model, which runs on no Claude or ChatGPT profile; (b) the effort selector is disabled for a model that offers no effort (only Default is
/// listed); (c) all four are disabled while a streaming process is alive for the open session (FR.19.8), and enabled again when it ends. Disabling never
/// changes a selection: the values stay shown and come back interactive as they were.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class SessionPaneViewModel
{
	private static readonly string[] SelectorLockProperties =
		[nameof(IsModelSelectorEnabled), nameof(IsEffortSelectorEnabled), nameof(IsProfileSelectorEnabled)];

	/// <summary>(c) The model selector: disabled while the session's streaming process is alive.</summary>
	public bool IsModelSelectorEnabled => !IsStreamingProcessAlive;

	/// <summary>(b) and (c) The effort selector: disabled when the selected model offers no effort, or while the streaming process is alive.</summary>
	public bool IsEffortSelectorEnabled => !IsStreamingProcessAlive && Efforts.Any(e => e.IsSelectable && e.Id != Constants.TurnTexts.DefaultOption);

	/// <summary>(a) and (c) The profile selector: disabled for an API or local model, or while the streaming process is alive.</summary>
	public bool IsProfileSelectorEnabled => !IsStreamingProcessAlive && SelectedModel?.Provider is not (ModelProvider.Api or ModelProvider.Ollama);

	/// <summary>The open session's streaming process is alive (kept by the command-bar toggles from the detail and the state pushes).</summary>
	private bool IsStreamingProcessAlive => Toggles?.IsStreamingAlive == true;

	private void InitializeSelectorLocks()
	{
		Toggles.PropertyChanged += OnTogglesChangedForLocks;
		Efforts.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEffortSelectorEnabled));
		PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(SelectedModel))
				OnPropertyChanged(nameof(IsProfileSelectorEnabled));
		};
		UpdateSelectorLocks();
	}

	private void OnTogglesChangedForLocks(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(CommandTogglesViewModel.IsStreamingAlive))
			UpdateSelectorLocks();
	}

	private void UpdateSelectorLocks()
	{
		LocalTools.IsLocked = IsStreamingProcessAlive;
		foreach (var name in SelectorLockProperties)
			OnPropertyChanged(name);
	}
}
