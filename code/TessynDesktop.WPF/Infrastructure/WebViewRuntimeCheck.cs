using Microsoft.Web.WebView2.Core;

namespace TessynDesktop.WPF.Infrastructure;

/// <summary>Detects a missing WebView2 Evergreen runtime before WebView2 is first used (FR.35), so the client can explain it instead of crashing.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class WebViewRuntimeCheck
{
	private readonly Func<string?> _probe;

	public WebViewRuntimeCheck() : this(() => CoreWebView2Environment.GetAvailableBrowserVersionString())
	{
	}

	/// <param name="probe">Returns the installed runtime's version; throws <see cref="WebView2RuntimeNotFoundException"/> or returns nothing when there is none.</param>
	public WebViewRuntimeCheck(Func<string?> probe)
	{
		_probe = probe;
	}

	/// <summary>True when an Evergreen runtime is installed.</summary>
	public bool IsInstalled()
	{
		try
		{
			return !string.IsNullOrWhiteSpace(_probe());
		}
		catch (WebView2RuntimeNotFoundException)
		{
			return false;
		}
	}
}
