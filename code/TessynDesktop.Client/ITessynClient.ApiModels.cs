using TessynDesktop.Models.Remote;

namespace TessynDesktop.Client;

/// <summary>
/// FR.34 (tdcp-spec 10.A15): the API key store and the API model definitions. All methods are loopback only; the daemon announces them with the
/// <c>apiModels.admin</c> capability. <c>apiModels.changed</c> arrives as a notification (<see cref="ApiModelsNotificationExtensions"/> reads it).
/// <c>apiKeys.set</c> is the only call that carries a key value: the client never logs it, and no result carries one.
/// </summary>
public partial interface ITessynClient
{
	/// <summary><c>apiKeys.list</c>: the stored key names with the ids of the models that use each. Never a value.</summary>
	Task<ApiKeysListResult> ApiKeysListAsync(CancellationToken cancellationToken = default);

	/// <summary><c>apiKeys.set</c>: creates or replaces a key (write-only). An invalid name or value is a <c>-32602</c> error.</summary>
	Task<ApiKeySetResult> ApiKeysSetAsync(string name, string value, CancellationToken cancellationToken = default);

	/// <summary><c>apiKeys.delete</c>: refused (<c>-32602</c>) while a model uses the key; the message names the models.</summary>
	Task<ApiKeyDeleteResult> ApiKeysDeleteAsync(string name, CancellationToken cancellationToken = default);

	/// <summary><c>apiModels.list</c>: every definition with <c>HasKey</c>.</summary>
	Task<ApiModelsListResult> ApiModelsListAsync(CancellationToken cancellationToken = default);

	/// <summary><c>apiModels.save</c>: creates (empty id) or updates a definition; answers it with its id. An invalid member is a <c>-32602</c> error naming it.</summary>
	Task<ApiModelDto> ApiModelsSaveAsync(ApiModelDto model, CancellationToken cancellationToken = default);

	/// <summary><c>apiModels.delete</c>.</summary>
	Task<ApiModelDeleteResult> ApiModelsDeleteAsync(string id, CancellationToken cancellationToken = default);

	/// <summary><c>apiModels.test</c>: runs the Test of FR.34.8 on the given, possibly unsaved, fields. Sends real requests, so it uses the interactive timeout.</summary>
	Task<ApiModelTestResultDto> ApiModelsTestAsync(ApiModelDto model, CancellationToken cancellationToken = default);
}
