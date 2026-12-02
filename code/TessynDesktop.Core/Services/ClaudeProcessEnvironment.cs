using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TessynDesktop.Models;

namespace TessynDesktop.Services;

/// <summary>
/// The environment of a <c>claude</c> CLI process by route (FR.34.11, FR.34.12, FR.12.14, FR.12.20). A pure function over a dictionary, so
/// it is tested without starting a process. It never receives a provider key: an API turn gets only the gateway token.
/// </summary>
/// <remarks>Created by Claude</remarks>
public static class ClaudeProcessEnvironment
{
	/// <summary>
	/// Prepares <paramref name="env"/> (the inherited environment of the daemon) for the CLI.
	/// </summary>
	/// <param name="env">The process's environment; edited in place.</param>
	/// <param name="route">Where the CLI sends its requests.</param>
	/// <param name="profileConfigDir">The session's profile folder; null or empty = the Default profile (no <c>CLAUDE_CONFIG_DIR</c>).</param>
	/// <param name="httpsProxy"><c>AppSettings.HttpsProxy</c>; null or blank = none.</param>
	/// <param name="gatewayPort">The listener's live port; only for an API route.</param>
	/// <param name="gatewayToken">The gateway token minted for this process; only for an API route.</param>
	public static void Apply(
		IDictionary<string, string?> env,
		ModelRoute route,
		string? profileConfigDir,
		string? httpsProxy,
		int gatewayPort = 0,
		string? gatewayToken = null)
	{
		// A stray key or base URL in the daemon's own environment must never reach the CLI (FR.34.11): every inherited
		// ANTHROPIC_* and CLAUDE_CODE_* variable goes, then the route sets what it needs.
		foreach (var key in env.Keys.Where(IsStripped).ToList())
			env.Remove(key);

		// Remove CLAUDECODE so claude doesn't refuse to run inside another claude session.
		env.Remove("CLAUDECODE");

		switch (route.Kind)
		{
			case ModelRouteKind.Api:
				ApplyApi(env, route.Api ?? throw new ArgumentException("An API route needs its model.", nameof(route)),
					profileConfigDir, httpsProxy, gatewayPort, gatewayToken);
				break;

			case ModelRouteKind.Ollama:
				ApplyOllama(env, route.OllamaBaseUrl, profileConfigDir);
				break;

			default:
				ApplyAnthropic(env, profileConfigDir, httpsProxy);
				break;
		}
	}

	private static bool IsStripped(string name) =>
		Constants.ApiRoute.StrippedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

	private static void ApplyAnthropic(IDictionary<string, string?> env, string? profileConfigDir, string? httpsProxy)
	{
		if (!string.IsNullOrEmpty(profileConfigDir))
			env[Constants.ApiRoute.ConfigDirVariable] = profileConfigDir;

		// FR.12.20: offload the CLI's internal background/small-task calls onto Haiku so they don't compete with the session's
		// primary (possibly Opus/Sonnet) model.
		env[Constants.ApiRoute.SmallFastModelVariable] = Constants.ClaudeAssist.PreferredModelId;

		if (!string.IsNullOrWhiteSpace(httpsProxy))
		{
			env["HTTPS_PROXY"] = httpsProxy;
			env["HTTP_PROXY"]  = httpsProxy;
			env["NODE_TLS_REJECT_UNAUTHORIZED"] = "0";
		}
	}

	private static void ApplyOllama(IDictionary<string, string?> env, string? baseUrl, string? profileConfigDir)
	{
		// Local model routing (FR.12.14): redirect Claude SDK to the Ollama endpoint. The proxy is not used - billing is local hardware.
		// ANTHROPIC_BASE_URL must be the bare host without /v1 - the Anthropic SDK appends /v1/messages internally.
		// ANTHROPIC_API_KEY must be non-empty; the SDK rejects an empty string before sending the request, so the "ollama" placeholder
		// is used for both. ANTHROPIC_SMALL_FAST_MODEL is deliberately not set: it would keep a second local model resident.
		env[Constants.ApiRoute.BaseUrlVariable]   = (baseUrl ?? string.Empty).TrimEnd('/');
		env[Constants.ApiRoute.AuthTokenVariable] = Constants.Ollama.AuthToken;
		env[Constants.ApiRoute.ApiKeyVariable]    = Constants.Ollama.AuthToken;

		// FR.34.12: the conversation lives in the profile's folder for every route, so --resume finds it after a model switch.
		if (!string.IsNullOrEmpty(profileConfigDir))
			env[Constants.ApiRoute.ConfigDirVariable] = profileConfigDir;
	}

	private static void ApplyApi(
		IDictionary<string, string?> env,
		ApiModelDefinition model,
		string? profileConfigDir,
		string? httpsProxy,
		int gatewayPort,
		string? gatewayToken)
	{
		if (gatewayPort <= 0 || string.IsNullOrEmpty(gatewayToken))
			throw new InvalidOperationException(Constants.ApiModels.ListenerDownMessage);

		env[Constants.ApiRoute.BaseUrlVariable] = string.Format(CultureInfo.InvariantCulture, Constants.ApiRoute.GatewayBaseUrlFormat, gatewayPort, model.Id);
		env[Constants.ApiRoute.AuthTokenVariable] = gatewayToken;
		// Empty on purpose: the CLI must not send an x-api-key of its own, and no provider key is ever in its environment (FR.34.26).
		env[Constants.ApiRoute.ApiKeyVariable] = string.Empty;

		// Background calls, WebFetch and subagents never ask for a Claude model.
		foreach (var variable in Constants.ApiRoute.ModelVariables)
			env[variable] = model.Id;

		env[Constants.ApiRoute.DisableNonessentialTrafficVariable] = "1";

		// Only when set (FR.34.19); with none the CLI's own default applies. CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS is never set (FR.34.11).
		if (model.ContextWindow is { } window)
			env[Constants.ApiRoute.AutoCompactWindowVariable] = window.ToString(CultureInfo.InvariantCulture);
		if (model.MaxOutputTokens is { } maxOutput)
			env[Constants.ApiRoute.MaxOutputTokensVariable] = maxOutput.ToString(CultureInfo.InvariantCulture);

		if (!string.IsNullOrEmpty(profileConfigDir))
			env[Constants.ApiRoute.ConfigDirVariable] = profileConfigDir;

		// The CLI's tools and WebFetch need the proxy, the gateway hop (loopback) must not use it (FR.34.11). NODE_TLS_REJECT_UNAUTHORIZED is
		// not set: the CLI makes no TLS connection to the provider.
		var proxyInherited = env.ContainsKey("HTTPS_PROXY") || env.ContainsKey("HTTP_PROXY")
			|| env.ContainsKey("https_proxy") || env.ContainsKey("http_proxy");
		if (!string.IsNullOrWhiteSpace(httpsProxy))
		{
			env["HTTPS_PROXY"] = httpsProxy;
			env["HTTP_PROXY"]  = httpsProxy;
			env[Constants.ApiRoute.NoProxyVariable] = Constants.ApiRoute.NoProxyValue;
		}
		else if (proxyInherited)
			env[Constants.ApiRoute.NoProxyVariable] = Constants.ApiRoute.NoProxyValue;
	}
}
