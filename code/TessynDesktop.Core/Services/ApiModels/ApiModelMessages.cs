using System.Linq;

namespace TessynDesktop.Services.ApiModels;

/// <summary>User-facing texts that several callers build from the registry (FR.34.22, FR.34.25).</summary>
/// <remarks>Created by Claude</remarks>
public static class ApiModelMessages
{
	/// <summary>The error of an unknown API model: the id and the API models (<c>api:&lt;slug&gt; (Display name)</c>, the first 12, then <c>(+N more)</c>), or the "none defined" text.</summary>
	public static string UnknownModel(string model, IApiModelRegistry registry)
	{
		var all = registry.GetAll();
		if (all.Count == 0)
			return string.Format(Constants.ApiModels.UnknownModelNoneDefinedMessageFormat, model);

		var shown = all.Take(Constants.ApiModels.MaxListedModels)
			.Select(m => string.Format(Constants.ApiModels.UnknownModelListEntryFormat, m.Id, m.DisplayName));
		var list = string.Join(Constants.ApiModels.UnknownModelListSeparator, shown);
		if (all.Count > Constants.ApiModels.MaxListedModels)
			list += " " + string.Format(Constants.ApiModels.UnknownModelMoreFormat, all.Count - Constants.ApiModels.MaxListedModels);

		return string.Format(Constants.ApiModels.UnknownModelMessageFormat, model, list);
	}
}
