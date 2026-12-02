namespace TessynDesktop.WPF;

/// <summary>Texts of the missing-WebView2-runtime message (FR.35): the client cannot render without the Evergreen runtime, so it says so instead of crashing.</summary>
/// <remarks>Created by Claude</remarks>
public static partial class Constants
{
	public static class WebViewRuntime
	{
		public const string DownloadUrl = "https://developer.microsoft.com/microsoft-edge/webview2/";
		public const string MissingTitle = "Tessyn needs the WebView2 runtime";
		public const string MissingMessage =
			"Tessyn shows its content with the Microsoft Edge WebView2 runtime, and it is not installed on this computer.\n\n"
			+ "Download the Evergreen runtime from:\n" + DownloadUrl + "\n\n"
			+ "Install it, then start Tessyn again.\n\n"
			+ "Open the download page now?";
	}
}
