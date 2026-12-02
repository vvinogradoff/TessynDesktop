using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TessynDesktop.WPF.ViewModels;

/// <summary>
/// The small update notice with its link. Hidden until an update source finds something. Its <see cref="State"/> decides text, link and what the link does:
/// <see cref="UpdateNoticeState.Ready"/> (the default, FR.32.3) "A newer build is ready ... Restart now"; for a release install (FR.35) "A new release is available (v). Download and Install",
/// "Downloading v...", "The download of v failed: reason. Retry", and again Ready once the release is staged.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class UpdateNoticeViewModel : ObservableObject
{
	[ObservableProperty]
	private bool _isVisible;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Text), nameof(LinkText), nameof(IsLinkVisible))]
	private UpdateNoticeState _state = UpdateNoticeState.Ready;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Text))]
	private string _version = string.Empty;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Text))]
	private string _reason = string.Empty;

	public string Text => State switch
	{
		UpdateNoticeState.ReleaseAvailable => string.Format(Constants.Release.AvailableFormat, Version),
		UpdateNoticeState.Downloading => string.Format(Constants.Release.DownloadingFormat, Version),
		UpdateNoticeState.DownloadFailed => string.Format(Constants.Release.FailedFormat, Version, Reason),
		_ => Constants.Switch.UpdateReadyText,
	};

	public string LinkText => State switch
	{
		UpdateNoticeState.ReleaseAvailable => Constants.Release.DownloadAndInstallText,
		UpdateNoticeState.DownloadFailed => Constants.Release.RetryText,
		_ => Constants.Switch.RestartNowText,
	};

	/// <summary>False while the download runs: there is nothing to click.</summary>
	public bool IsLinkVisible => State != UpdateNoticeState.Downloading;

	public string RestartNowText => Constants.Switch.RestartNowText;

	/// <summary>What "Restart now" does (set by the live update service); null = nothing.</summary>
	public Action? RestartHandler { get; set; }

	/// <summary>What "Download and Install" and "Retry" do (set by the release update service); null = nothing.</summary>
	public Action? DownloadHandler { get; set; }

	/// <summary>Shows the notice in <paramref name="state"/> (the release flow); <paramref name="version"/> and <paramref name="reason"/> fill its text.</summary>
	public void Show(UpdateNoticeState state, string version = "", string reason = "")
	{
		Version = version;
		Reason = reason;
		State = state;
		IsVisible = true;
	}

	/// <summary>Hides the notice.</summary>
	public void Hide() => IsVisible = false;

	[RelayCommand]
	private void RestartNow() => RestartHandler?.Invoke();

	/// <summary>The one link: it starts the download in the release states and restarts in the ready state.</summary>
	[RelayCommand]
	private void Link()
	{
		if (State == UpdateNoticeState.Ready)
			RestartHandler?.Invoke();
		else
			DownloadHandler?.Invoke();
	}
}
