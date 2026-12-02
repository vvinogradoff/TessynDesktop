namespace TessynDesktop.Services.ApiModels;

/// <summary>The name and value rules of the API key store (FR.34.4), shared by the store, the registry and the Settings tab.</summary>
/// <remarks>Created by Claude</remarks>
public static class ApiKeyRules
{
	private static readonly char[] LineBreaks = ['\r', '\n'];

	/// <summary>1-64 characters from letters, digits, space, '.', '_', '-'; no leading or trailing space.</summary>
	public static bool IsValidName(string? name)
	{
		if (string.IsNullOrEmpty(name) || name.Length > ApiModelRuleConstants.MaxKeyNameLength)
			return false;
		if (name[0] == ' ' || name[^1] == ' ')
			return false;
		foreach (var c in name)
		{
			var ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == ' ' || c == '.' || c == '_' || c == '-';
			if (!ok)
				return false;
		}
		return true;
	}

	/// <summary>The value as stored: trimmed of surrounding spaces and line breaks.</summary>
	public static string NormalizeValue(string? value) => (value ?? string.Empty).Trim();

	/// <summary>Non-empty, at most 8,192 characters, no line breaks (tested on the trimmed value).</summary>
	public static bool IsValidValue(string? trimmedValue)
		=> !string.IsNullOrEmpty(trimmedValue)
		&& trimmedValue.Length <= ApiModelRuleConstants.MaxKeyValueLength
		&& trimmedValue.IndexOfAny(LineBreaks) < 0;
}
