using System;
using System.Text;

namespace TessynDesktop.Services.ApiModels;

/// <summary>Helpers for API model ids (FR.34.2).</summary>
/// <remarks>Created by Claude</remarks>
public static class ApiModelIds
{
	/// <summary>True when <paramref name="id"/> starts with <c>api:</c>, case-insensitively.</summary>
	public static bool IsApiModelId(string? id)
		=> id is not null && id.StartsWith(Constants.ApiModels.IdPrefix, StringComparison.OrdinalIgnoreCase);

	/// <summary>The slug of a display name: lower case, every run outside a-z0-9 becomes one '-', trimmed of '-', at most 40 characters; empty becomes "model".</summary>
	public static string MakeSlug(string displayName)
	{
		var sb = new StringBuilder();
		var pendingDash = false;
		foreach (var raw in displayName ?? string.Empty)
		{
			var c = char.ToLowerInvariant(raw);
			if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
			{
				if (pendingDash && sb.Length > 0)
					sb.Append('-');
				pendingDash = false;
				sb.Append(c);
			}
			else
			{
				pendingDash = true;
			}
		}

		var slug = sb.ToString();
		if (slug.Length > Constants.ApiModels.MaxSlugLength)
			slug = slug[..Constants.ApiModels.MaxSlugLength].TrimEnd('-');
		return slug.Length == 0 ? Constants.ApiModels.FallbackSlug : slug;
	}
}
