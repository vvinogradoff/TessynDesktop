using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TessynDesktop.WPF.Infrastructure;
using TessynDesktop.WPF.Rendering;
using TessynDesktop.WPF.Services;

namespace TessynDesktop.WPF.ViewModels;

/// <summary>
/// The file preview pane (FR.23.18, FR.26.5): reads the file behind a handle through <see cref="IFilePreviewLoader"/> (chunked, with
/// progress, cancel and size limits) and shows it on the sandboxed <see cref="IPreviewSurface"/>. Markdown and html are rendered (source/rendered
/// toggle; html static in a sandboxed frame, FR.26.8), text and code are shown as monospace text (svg too: displayed, never rendered), images and video play from the
/// preview cache, and a PDF only offers "Open in default app". Opening externally is limited to <see cref="ExternalOpenPolicy"/>'s
/// allowlist and goes through <see cref="IExternalFileLauncher"/>. Contains no WPF types.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class FilePreviewViewModel : ObservableObject, IDisposable
{
	private readonly IFilePreviewLoader _loader;
	private readonly IPreviewSurface _surface;
	private readonly IMarkdownRenderer _markdown;
	private readonly IExternalFileLauncher _external;
	private readonly ExternalOpenPolicy _openPolicy;
	private readonly PreviewFileStore _store;
	private readonly IUrlLauncher _launcher;
	private readonly IUiDispatcher _ui;
	private readonly ILogger<FilePreviewViewModel> _logger;
	private readonly IVideoThumbnailService? _thumbnails;
	private readonly IOriginalFileLauncher? _original;
	private readonly bool _ownsSurface;
	private readonly Dictionary<string, string> _openedVideos = new(StringComparer.Ordinal);
	private readonly Dictionary<string, string> _openedCopies = new(StringComparer.Ordinal);

	private CancellationTokenSource? _cts;
	private int _loadToken;
	private string? _handle;
	private string? _originalPath;
	private string? _rawName;
	private string? _cachedPath;
	private string? _markdownSource;
	private string? _markdownHtml;
	private string? _htmlSource;
	private Task _loadTask = Task.CompletedTask;

	[ObservableProperty]
	private bool _isOpen;

	[ObservableProperty]
	private string _title = string.Empty;

	[ObservableProperty]
	private bool _isLoading;

	[ObservableProperty]
	private double _progress;

	[ObservableProperty]
	private string? _message;

	/// <summary>A failure (read error, refused file), shown in the pane without blocking anything.</summary>
	[ObservableProperty]
	private string? _error;

	[ObservableProperty]
	private PreviewKind _kind;

	[ObservableProperty]
	private bool _showSource;

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(OpenExternalCommand))]
	private bool _canOpenExternally;

	public FilePreviewViewModel(
		IFilePreviewLoader loader,
		IPreviewSurface surface,
		IMarkdownRenderer markdown,
		IExternalFileLauncher external,
		ExternalOpenPolicy openPolicy,
		PreviewFileStore store,
		IUrlLauncher launcher,
		IUiDispatcher ui,
		ILogger<FilePreviewViewModel> logger,
		IVideoThumbnailService? thumbnails = null,
		bool ownsSurface = false,
		IOriginalFileLauncher? original = null)
	{
		_ownsSurface = ownsSurface;
		_original = original;
		_thumbnails = thumbnails;
		_loader = loader;
		_surface = surface;
		_markdown = markdown;
		_external = external;
		_openPolicy = openPolicy;
		_store = store;
		_launcher = launcher;
		_ui = ui;
		_logger = logger;
		_surface.LinkClicked += OnLinkClicked;
		_surface.Rendered += OnRendered;
	}

	/// <summary>The surface this view model draws on; the pane attaches its WebView2 to it (a preview window has its own, the side pane the shared one).</summary>
	public IPreviewSurface Surface => _surface;

	/// <summary>True for a markdown or html file, which can be shown as rendered output or as source.</summary>
	public bool CanToggleSource => Kind is PreviewKind.Markdown or PreviewKind.Html && !IsLoading && Error == null;

	/// <summary>The size limit applies to a PDF too, but it is never shown; the pane only offers to open it.</summary>
	public bool IsPdf => Kind == PreviewKind.Pdf;

	/// <summary>Completes when the current load (if any) has finished.</summary>
	public Task WhenIdleAsync() => _loadTask;

	/// <summary>Opens the file behind a handle; replaces what the pane shows, cancelling a load still running.</summary>
	public Task OpenAsync(PreviewTarget target)
	{
		CancelCore();
		Reset();
		IsOpen = true;
		Title = target.Name;
		_handle = target.Handle;
		_originalPath = target.OriginalPath;
		IsLoading = true;
		var token = ++_loadToken;
		var cts = _cts = new CancellationTokenSource();
		_loadTask = LoadAsync(target.Handle, token, cts.Token);
		return _loadTask;
	}

	/// <summary>
	/// Copies the image behind a handle into the preview cache for the transcript's inline image (FR.26.5) and returns its cache URL; null when
	/// the file is not an image the cache accepts, is over the image limit or could not be read. The preview pane is not touched.
	/// </summary>
	public async Task<string?> CacheImageAsync(string handle, CancellationToken cancellationToken)
	{
		var loaded = await _loader.LoadAsync(handle, saveToFile: true, progress: null, cancellationToken);
		return loaded.Refusal == null && loaded.Kind == PreviewKind.Image && loaded.FilePath != null ? _store.UrlOf(loaded.FilePath) : null;
	}

	/// <summary>
	/// Makes the first-frame picture of the video behind a handle for the transcript's inline video (FR.26.6): the video is copied into the preview
	/// cache only long enough for the shell to read it, the frame is saved next to it as a PNG and its cache URL returned. Null when the file is not a
	/// video the cache accepts, is over <see cref="Constants.Limits.MaxInlineVideoBytes"/>, or no frame could be made. The preview pane is not touched.
	/// </summary>
	public async Task<string?> CacheVideoFrameAsync(string handle, long size, CancellationToken cancellationToken)
	{
		if (_thumbnails == null || size > Constants.Limits.MaxInlineVideoBytes)
			return null;

		var loaded = await _loader.LoadAsync(handle, saveToFile: true, progress: null, cancellationToken);
		try
		{
			if (loaded.Refusal != null || loaded.Kind != PreviewKind.Video || loaded.FilePath == null)
				return null;

			var frame = _store.NewFilePath(".png");
			if (await _thumbnails.TryCreateAsync(loaded.FilePath, frame, Constants.Limits.InlineVideoFramePixels, cancellationToken))
				return _store.UrlOf(frame);

			_store.Delete(frame);
			return null;
		}
		finally
		{
			_store.Delete(loaded.FilePath);   // the video itself is not kept: opening it fetches it again
		}
	}

	/// <summary>
	/// Opens the video behind a handle in the system's default media player (FR.26.6): copied into the preview cache (once per <paramref name="key"/>)
	/// and launched through <see cref="IExternalFileLauncher"/>, so the allowlist and the cache-only rule apply. False when it could not be fetched or
	/// started. The preview pane is not touched.
	/// </summary>
	public async Task<bool> OpenVideoInDefaultPlayerAsync(string handle, string key, CancellationToken cancellationToken)
	{
		if (_openedVideos.TryGetValue(key, out var cached) && File.Exists(cached))
			return _external.TryOpen(cached);

		var loaded = await _loader.LoadAsync(handle, saveToFile: true, progress: null, cancellationToken);
		if (loaded.Refusal != null || loaded.Kind != PreviewKind.Video || loaded.FilePath == null)
		{
			_store.Delete(loaded.FilePath);
			return false;
		}

		_openedVideos[key] = loaded.FilePath;
		_logger.LogInformation("Opening an inline video in the default player: {Name} ({Size} bytes)", loaded.Name, loaded.Size);
		return _external.TryOpen(loaded.FilePath);
	}

	/// <summary>
	/// Opens the cache copy of the file behind a handle in the default app (FR.26.10 fallback when the original cannot be reached): copied into the preview cache
	/// once per <paramref name="key"/> and launched through <see cref="IExternalFileLauncher"/>, whose type and cache-only gates apply. False when it could not be
	/// fetched or started.
	/// </summary>
	public async Task<bool> OpenCacheCopyInDefaultAppAsync(string handle, string key, CancellationToken cancellationToken)
	{
		if (_openedCopies.TryGetValue(key, out var cached) && File.Exists(cached))
			return _external.TryOpen(cached);

		var loaded = await _loader.LoadAsync(handle, saveToFile: true, progress: null, cancellationToken);
		if (loaded.Refusal != null || loaded.FilePath == null)
		{
			_store.Delete(loaded.FilePath);
			return false;
		}

		_openedCopies[key] = loaded.FilePath;
		_logger.LogInformation("Opening the cache copy in the default app: {Name} ({Size} bytes)", loaded.Name, loaded.Size);
		return _external.TryOpen(loaded.FilePath);
	}

	/// <summary>Shows a failure instead of a file (for example <c>file.preview</c> refused the path).</summary>
	public void ShowError(string name, string message)
	{
		CancelCore();
		Reset();
		IsOpen = true;
		Title = name;
		Error = message;
	}

	private async Task LoadAsync(string handle, int token, CancellationToken cancellationToken)
	{
		try
		{
			var loaded = await _loader.LoadAsync(handle, saveToFile: false, new UiProgress(this, token), cancellationToken);
			if (token != _loadToken)
				return;

			// Markdown is parsed on a worker thread (up to 2 MB of pathological input must not freeze the pane), capped, and guarded: when it cannot
			// be rendered the source is shown instead (V6).
			string? html = null;
			var renderNote = (string?)null;
			if (loaded.Kind == PreviewKind.Markdown && loaded.Refusal == null)
			{
				var text = loaded.Text ?? string.Empty;
				var part = text.Length > Constants.Limits.MaxMarkdownChars ? text[..Constants.Limits.MaxMarkdownChars] : text;
				try
				{
					html = await Task.Run(() => _markdown.RenderMarkdown(part), cancellationToken);
					if (part.Length < text.Length)
						renderNote = "Rendered the first part only; the source shows all of it.";
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
				{
					_logger.LogInformation(ex, "Markdown could not be rendered; showing the source");
					renderNote = "The markdown could not be rendered; showing the source.";
				}

				if (token != _loadToken)
					return;
			}

			Apply(loaded, html, renderNote);
		}
		catch (OperationCanceledException)
		{
			if (token == _loadToken)
				Message = "Cancelled.";
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Reading the preview file failed");
			if (token == _loadToken)
				Error = "Could not read the file: " + ex.Message;
		}
		finally
		{
			if (token == _loadToken)
				FinishLoading();
		}
	}

	private void Apply(LoadedPreview loaded, string? markdownHtml, string? renderNote)
	{
		_rawName = loaded.Name;
		Title = _openPolicy.DisplayName(loaded.Name);
		Kind = loaded.Kind;
		_logger.LogInformation("Preview opened: {Name} ({Kind}, {Size} bytes){Refused}", loaded.Name, loaded.Kind, loaded.Size, loaded.Refusal == null ? string.Empty : " refused");
		_cachedPath = loaded.FilePath;
		CanOpenExternally = _openPolicy.Decide(loaded.Name, lifted: true) != ExternalOpenDecision.Refused && (loaded.Refusal == null || loaded.Kind == PreviewKind.Unsupported);   // every file that is not refused (FR.26.10): a type without a preview still opens in the OS
		if (loaded.Refusal != null)
		{
			Error = loaded.Refusal;
			return;
		}

		switch (loaded.Kind)
		{
			case PreviewKind.Markdown:
				_markdownSource = loaded.Text ?? string.Empty;
				_markdownHtml = markdownHtml;
				if (markdownHtml == null)
					_surface.ShowText(_markdownSource);   // not renderable: the source
				else
					ShowCurrentMarkdown();
				Message = renderNote;
				break;
			case PreviewKind.Html:
				_htmlSource = loaded.Text ?? string.Empty;
				ShowCurrentHtml();
				break;
			case PreviewKind.Text:
				_surface.ShowText(loaded.Text ?? string.Empty);
				break;
			case PreviewKind.Image:
				_surface.ShowImage(_store.UrlOf(loaded.FilePath!));
				break;
			case PreviewKind.Video when !Constants.FileTypes.Video.Contains(_openPolicy.ExtensionOf(loaded.Name) ?? string.Empty):
				Message = Constants.Texts.VideoOpensExternallyHint;   // mkv, avi, wmv: the page cannot play them, the default player can
				break;
			case PreviewKind.Video:
				_surface.ShowVideo(_store.UrlOf(loaded.FilePath!));
				break;
			case PreviewKind.Pdf:
				Message = Constants.Texts.PdfHint;
				break;
		}

		if (loaded.Truncated)
			Message = Constants.Texts.PreviewTruncated;
	}

	private void ShowCurrentMarkdown()
	{
		if (ShowSource)
			_surface.ShowText(_markdownSource ?? string.Empty);
		else
			_surface.ShowMarkdown(_markdownHtml ?? string.Empty);
	}

	private void ShowCurrentHtml()
	{
		if (ShowSource)
			_surface.ShowText(_htmlSource ?? string.Empty);
		else
			_surface.ShowHtml(_htmlSource ?? string.Empty);
	}

	partial void OnShowSourceChanged(bool value)
	{
		if (Kind == PreviewKind.Html && _htmlSource != null)
		{
			ShowCurrentHtml();
			return;
		}

		if (Kind == PreviewKind.Markdown && _markdownHtml != null)
			ShowCurrentMarkdown();
	}

	partial void OnKindChanged(PreviewKind value)
	{
		OnPropertyChanged(nameof(CanToggleSource));
		OnPropertyChanged(nameof(IsPdf));
	}

	partial void OnIsLoadingChanged(bool value)
	{
		OnPropertyChanged(nameof(CanToggleSource));
		CancelCommand.NotifyCanExecuteChanged();
		OpenExternalCommand.NotifyCanExecuteChanged();
	}

	partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(CanToggleSource));

	private void FinishLoading()
	{
		IsLoading = false;
		Progress = 0;
	}

	[RelayCommand(CanExecute = nameof(IsLoading))]
	private void Cancel() => _cts?.Cancel();

	[RelayCommand]
	private void Close()
	{
		CancelCore();
		Reset();
		IsOpen = false;
		Title = string.Empty;
		_surface.Clear();
	}

	private bool CanOpen() => CanOpenExternally && !IsLoading;

	/// <summary>
	/// Opens the original file in the system's default app (FR.26.10), or its folder for a program or script; without a reachable original the cache copy opens,
	/// downloaded first when it is not in the cache yet (a PDF, a markdown or text file).
	/// </summary>
	[RelayCommand(CanExecute = nameof(CanOpen))]
	private async Task OpenExternalAsync()
	{
		var name = _rawName ?? Title;   // the policy judges the real name, never the display form
		var handle = _handle;
		if (handle == null || _openPolicy.Decide(name, lifted: true) == ExternalOpenDecision.Refused)
			return;

		// The original first (FR.26.10): a program or script shows its folder; an unreachable original falls back to the cache copy below.
		if (_originalPath != null && _original != null)
		{
			switch (_original.TryOpenOriginal(_originalPath))
			{
				case OriginalOpenResult.Opened:
					return;
				case OriginalOpenResult.ShownInFolder:
					Message = Constants.Texts.OpenedFolderNote;
					return;
				case OriginalOpenResult.Refused or OriginalOpenResult.Failed:
					Message = Constants.Texts.OpenInDefaultAppFailed;
					return;
			}
		}

		if (!_openPolicy.IsAllowed(name))
		{
			Message = Constants.Texts.NotStartedNote;   // no original to show: a program or script has no cache copy to launch
			return;
		}

		var token = _loadToken;
		try
		{
			var path = _cachedPath;
			if (path == null)
			{
				IsLoading = true;
				_cts = new CancellationTokenSource();
				var loaded = await _loader.LoadAsync(handle, saveToFile: true, new UiProgress(this, token), _cts.Token);
				if (token != _loadToken)
				{
					_store.Delete(loaded.FilePath);
					return;
				}

				if (loaded.Refusal != null)
				{
					Error = loaded.Refusal;
					return;
				}

				path = _cachedPath = loaded.FilePath;
			}

			if (path == null || !_external.TryOpen(path))
				Message = "The file could not be opened in the default app.";
		}
		catch (OperationCanceledException)
		{
			Message = "Cancelled.";
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Opening the preview file externally failed");
			Error = "Could not open the file: " + ex.Message;
		}
		finally
		{
			if (token == _loadToken)
				FinishLoading();
		}
	}

	private void OnLinkClicked(object? sender, string url) => _ui.Post(() => _launcher.TryOpen(url));

	private void OnRendered(object? sender, PreviewRenderedEventArgs e)
	{
		if (!e.Ok)
			_ui.Post(() => Error ??= "The preview could not be shown.");
	}

	private void CancelCore()
	{
		_loadToken++;
		_cts?.Cancel();
		_cts?.Dispose();
		_cts = null;
		_store.Delete(_cachedPath);
		_cachedPath = null;
	}

	private void Reset()
	{
		_handle = null;
		_originalPath = null;
		_rawName = null;
		_markdownSource = null;
		_markdownHtml = null;
		_htmlSource = null;
		Kind = PreviewKind.Unsupported;
		Error = null;
		Message = null;
		Progress = 0;
		IsLoading = false;
		ShowSource = false;
		CanOpenExternally = false;
		_surface.Clear();
	}

	public void Dispose()
	{
		CancelCore();
		_surface.LinkClicked -= OnLinkClicked;
		_surface.Rendered -= OnRendered;
		if (_ownsSurface && _surface is IDisposable disposable)
			disposable.Dispose();
	}

	private sealed class UiProgress : IProgress<PreviewProgress>
	{
		private readonly FilePreviewViewModel _owner;
		private readonly int _token;

		public UiProgress(FilePreviewViewModel owner, int token)
		{
			_owner = owner;
			_token = token;
		}

		public void Report(PreviewProgress value) => _owner._ui.Post(() =>
		{
			if (_token == _owner._loadToken)
				_owner.Progress = value.Fraction;
		});
	}
}
