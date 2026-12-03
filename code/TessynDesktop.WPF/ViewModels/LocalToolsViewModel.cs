using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TessynDesktop.Client;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.ViewModels;

/// <summary>One line of the local-tools checklist.</summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class LocalToolItemViewModel : ObservableObject
{
	public LocalToolItemViewModel(string id, string label, bool isChecked)
	{
		Id = id;
		Label = label;
		_isChecked = isChecked;
	}

	public string Id { get; }

	public string Label { get; }

	[ObservableProperty]
	private bool _isChecked;
}

/// <summary>
/// The Local Tool Profile of the open session's directory (FR.12.21 to FR.12.23): a Tools button that is a master switch on a short click and opens the
/// checklist when held, every change stored at once through <c>localTools.set</c>. Shown only while the selected model is a local or an API one (FR.34.21: one stored selection for each, kept apart); dimmed when off.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class LocalToolsViewModel : ObservableObject
{
	private readonly ITessynClient _client;
	private readonly ILogger _logger;
	private readonly SessionOptionsViewModel _options;
	private string? _directoryId;
	private bool _showsTools;
	private bool _isApiKind;
	private LocalToolsDto? _profile;
	private bool _applying;
	private int _token;
	private int _storeSeq;

	[ObservableProperty]
	private bool _isVisible;

	[ObservableProperty]
	private bool _isEnabled;

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(ToggleEnabledCommand))]
	private bool _isLoaded;

	/// <summary>FR.11.16 (c): a streaming process is alive for the open session, so the control is disabled (the process keeps its tools). Its state is kept.</summary>
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(ToggleEnabledCommand))]
	private bool _isLocked;

	[ObservableProperty]
	private bool _includeCmxMcp;

	public LocalToolsViewModel(ITessynClient client, SessionOptionsViewModel options, ILogger logger)
	{
		_client = client;
		_options = options;
		_logger = logger;
	}

	/// <summary>Raised when a session opens and the checklist data is cleared: every view showing the checklist closes it (the open state belongs to each view, FR.6.24).</summary>
	public event EventHandler? Opened;

	public ObservableCollection<LocalToolItemViewModel> NativeTools { get; } = [];

	public ObservableCollection<LocalToolItemViewModel> McpServers { get; } = [];

	public string Tooltip => IsEnabled ? Constants.ToolbarTexts.LocalToolsOnTip : Constants.ToolbarTexts.LocalToolsOffTip;

	/// <summary>Completes when the last read or change has been answered (tests).</summary>
	public Task Idle { get; private set; } = Task.CompletedTask;

	partial void OnIsEnabledChanged(bool value) => OnPropertyChanged(nameof(Tooltip));

	/// <summary>A session opened (or none): the popup closes and nothing of the previous directory stays.</summary>
	public void Open(string? nodeId)
	{
		_token++;
		_directoryId = null;
		_profile = null;
		IsLoaded = false;
		Opened?.Invoke(this, EventArgs.Empty);
		Fill(NativeTools, []);
		Fill(McpServers, []);
		UpdateVisibility();
	}

	/// <summary>The detail of the open session names its directory; the profile is read once per directory.</summary>
	public void ApplyDetail(string directoryId)
	{
		if (directoryId == _directoryId)
			return;

		_directoryId = directoryId;
		UpdateVisibility();
		Idle = LoadAsync(directoryId, ++_token);
	}

	/// <summary>
	/// The model the user picked; a local or an API one shows the control (FR.34.21). Switching between the two shows the other kind's own selection and
	/// master switch, read from the daemon again.
	/// </summary>
	public void SetModel(ModelProvider? provider)
	{
		_showsTools = provider is ModelProvider.Ollama or ModelProvider.Api;
		var apiKind = provider == ModelProvider.Api;
		var changed = apiKind != _isApiKind;
		_isApiKind = apiKind;
		UpdateVisibility();

		if (changed && _directoryId is { } directoryId)
		{
			_profile = null;
			IsLoaded = false;
			Idle = LoadAsync(directoryId, ++_token);
		}
	}

	private void UpdateVisibility() => IsVisible = _showsTools && _directoryId != null;

	private async Task LoadAsync(string directoryId, int token)
	{
		try
		{
			var profile = _isApiKind
				? await _client.LocalToolsGetAsync(directoryId, RemoteProtocol.LocalTools.KindApi)
				: await _client.LocalToolsGetAsync(directoryId);
			if (token == _token)
				Apply(profile);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "localTools.get failed for {DirectoryId}", directoryId);
		}
	}

	private void Apply(LocalToolsDto profile)
	{
		_applying = true;
		try
		{
			_profile = profile;
			IsEnabled = profile.Enabled;
			IncludeCmxMcp = profile.IncludeCmxMcp;
			Fill(NativeTools, profile.AvailableNativeTools.Select(t => new LocalToolItemViewModel(t, t, profile.NativeTools.Contains(t))));
			Fill(McpServers, profile.AvailableMcpServers.Select(s => new LocalToolItemViewModel(s.Id, s.DisplayName, profile.IncludedMcpServerIds.Contains(s.Id))));
			IsLoaded = true;
		}
		finally
		{
			_applying = false;
		}
	}

	private void Fill(ObservableCollection<LocalToolItemViewModel> target, IEnumerable<LocalToolItemViewModel> items)
	{
		foreach (var old in target)
			old.PropertyChanged -= OnItemChanged;

		target.Clear();
		foreach (var item in items)
		{
			item.PropertyChanged += OnItemChanged;
			target.Add(item);
		}
	}

	private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (!_applying && e.PropertyName == nameof(LocalToolItemViewModel.IsChecked))
			Idle = StoreAsync(IsEnabled);
	}

	partial void OnIncludeCmxMcpChanged(bool value)
	{
		if (!_applying && _profile != null)
			Idle = StoreAsync(IsEnabled);
	}

	private bool CanToggleEnabled() => IsLoaded && !IsLocked;

	/// <summary>A short click: the master switch (FR.12.23.2); stored at once. Not while a streaming process is alive (FR.11.16).</summary>
	[RelayCommand(CanExecute = nameof(CanToggleEnabled))]
	private Task ToggleEnabledAsync() => Idle = StoreAsync(!IsEnabled);

	private async Task StoreAsync(bool enabled)
	{
		var directoryId = _directoryId;
		if (directoryId == null || _profile == null)
			return;

		var token = _token;
		var apiKind = _isApiKind;
		var seq = ++_storeSeq;
		var native = NativeTools.Where(t => t.IsChecked).Select(t => t.Id).ToList();
		var servers = McpServers.Where(s => s.IsChecked).Select(s => s.Id).ToList();
		IsEnabled = enabled;   // shows at once
		try
		{
			var stored = apiKind
				? await _client.LocalToolsSetAsync(directoryId, RemoteProtocol.LocalTools.KindApi, enabled, native, IncludeCmxMcp, servers)
				: await _client.LocalToolsSetAsync(directoryId, enabled, native, IncludeCmxMcp, servers);
			if (token == _token && seq == _storeSeq)   // a newer store has been sent since: this answer is stale
				_profile = stored;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "localTools.set failed for {DirectoryId}", directoryId);
			if (token == _token && seq == _storeSeq && _profile != null)
			{
				_options.Notice = Constants.ToolbarTexts.LocalToolsFailed + ex.Message;
				Apply(_profile);   // back to what the daemon has
			}
		}
	}
}
