using System.Globalization;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.Services;

/// <summary>The words of the status bar: the model line and the two usage meter labels (FR.18).</summary>
/// <remarks>Created by Claude</remarks>
public static class StatusBarText
{
	/// <summary>
	/// The model line: the model id, then "local" for a model that runs on this machine; an API model shows its display name and "API" (FR.34.18).
	/// There is no price part (FR.18.2 as amended).
	/// </summary>
	/// <param name="displayName">The model's display name; only an API model uses it (its id is an internal <c>api:&lt;slug&gt;</c>).</param>
	public static string Model(string? modelId, ModelProvider? provider, string? displayName = null)
	{
		if (string.IsNullOrEmpty(modelId) || modelId == Constants.TurnTexts.DefaultOption)
			return string.Empty;

		if (provider == ModelProvider.Ollama)
			return $"{modelId}  ·  {Constants.StatusBar.LocalModelSuffix}";

		if (provider == ModelProvider.Api)
			return $"{(string.IsNullOrEmpty(displayName) ? modelId : displayName)}  ·  {Constants.StatusBar.ApiModelSuffix}";

		return modelId;
	}

	/// <summary>FR.33.10: the model line of a GPT model, its display name and the plan it draws on (no prices).</summary>
	public static string GptModel(string displayName) => $"{displayName}  ·  {Constants.Codex.ChatGptPlanSuffix}";

	/// <summary>The top meter label (Claude's 5-hour window, a ChatGPT profile's primary window): see <see cref="Window"/>.</summary>
	public static string FiveHour(UsageWindowDto window) => Window(window, Constants.StatusBar.FiveHourId, Constants.Codex.FiveHourMinutes);

	/// <summary>The bottom meter label (Claude's 7-day window, a ChatGPT profile's secondary window): see <see cref="Window"/>.</summary>
	public static string SevenDay(UsageWindowDto window) => Window(window, Constants.StatusBar.SevenDayId, Constants.Codex.SevenDayMinutes);

	/// <summary>
	/// A meter label: the window's own label (<c>5h</c>, <c>7d</c>, <c>&lt;n&gt;h</c>, FR.33.10; an older daemon sends none, then the slot's), the percentage
	/// and, unless the reading is stale, the reset in local time: the time of day for a window of a day or less, the weekday for a longer one (FR.18.3).
	/// </summary>
	public static string Window(UsageWindowDto window, string fallbackLabel, int fallbackMinutes)
	{
		var label = string.IsNullOrEmpty(window.Label) ? fallbackLabel : window.Label;

		// FR.34.31: a dollar window shows the amount spent instead of the percentage.
		var amount = window.UsedUsd is { } usd
			? string.Format(CultureInfo.InvariantCulture, Constants.StatusBar.UsedUsdFormat, label, usd)
			: string.Format(CultureInfo.CurrentCulture, Constants.Codex.WindowFormat, label, window.Utilization);

		// A stale reading and a cumulative window (no reset, FR.34.31) show no reset.
		if (window.IsStale || window.IsCumulative == true)
			return amount;

		var shortWindow = (window.DurationMinutes ?? fallbackMinutes) <= Constants.Codex.ShortWindowMaxMinutes;
		var reset = string.Format(CultureInfo.CurrentCulture, shortWindow ? Constants.StatusBar.ResetShortSuffixFormat : Constants.StatusBar.ResetLongSuffixFormat,
			window.ResetsAtUtc.ToLocalTime());
		return amount + reset;
	}

	/// <summary>FR.33.10: the tooltip of a window that ran out of credits, with Codex's reason; null for any other window.</summary>
	public static string? ExhaustedToolTip(UsageWindowDto? window, string? reason) =>
		window?.IsExhausted == true
			? string.Format(CultureInfo.CurrentCulture, Constants.Codex.ExhaustedToolTipFormat,
				string.IsNullOrEmpty(reason) ? Constants.Codex.ExhaustedReasonUnknown : reason, window.ResetsAtUtc.ToLocalTime())
			: null;
}
