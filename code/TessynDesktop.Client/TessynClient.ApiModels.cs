using System.Text.Json;
using System.Text.Json.Nodes;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services;

namespace TessynDesktop.Client;

public sealed partial class TessynClient
{
	/// <inheritdoc />
	public Task<ApiKeysListResult> ApiKeysListAsync(CancellationToken cancellationToken = default) =>
		CallAsync<ApiKeysListResult>(RemoteProtocol.ApiModelsApi.KeysListMethod, null, cancellationToken);

	// The only call that carries a key value. CallAsync logs no parameters (nor does the daemon's dispatcher); keep it that way.
	/// <inheritdoc />
	public Task<ApiKeySetResult> ApiKeysSetAsync(string name, string value, CancellationToken cancellationToken = default) =>
		CallAsync<ApiKeySetResult>(RemoteProtocol.ApiModelsApi.KeysSetMethod, Params(("name", Node(name)), ("value", Node(value))), cancellationToken);

	/// <inheritdoc />
	public Task<ApiKeyDeleteResult> ApiKeysDeleteAsync(string name, CancellationToken cancellationToken = default) =>
		CallAsync<ApiKeyDeleteResult>(RemoteProtocol.ApiModelsApi.KeysDeleteMethod, Params(("name", Node(name))), cancellationToken);

	/// <inheritdoc />
	public Task<ApiModelsListResult> ApiModelsListAsync(CancellationToken cancellationToken = default) =>
		CallAsync<ApiModelsListResult>(RemoteProtocol.ApiModelsApi.ModelsListMethod, null, cancellationToken);

	/// <inheritdoc />
	public Task<ApiModelDto> ApiModelsSaveAsync(ApiModelDto model, CancellationToken cancellationToken = default) =>
		CallAsync<ApiModelDto>(RemoteProtocol.ApiModelsApi.ModelsSaveMethod, ModelParams(model), cancellationToken);

	/// <inheritdoc />
	public Task<ApiModelDeleteResult> ApiModelsDeleteAsync(string id, CancellationToken cancellationToken = default) =>
		CallAsync<ApiModelDeleteResult>(RemoteProtocol.ApiModelsApi.ModelsDeleteMethod, Params(("id", Node(id))), cancellationToken);

	/// <inheritdoc />
	public Task<ApiModelTestResultDto> ApiModelsTestAsync(ApiModelDto model, CancellationToken cancellationToken = default) =>
		CallAsync<ApiModelTestResultDto>(RemoteProtocol.ApiModelsApi.ModelsTestMethod, ModelParams(model), cancellationToken, _options.InteractiveRequestTimeout);

	private static JsonObject ModelParams(ApiModelDto model) =>
		Params(("model", JsonSerializer.SerializeToNode(model, TdcpJsonOptions.Default)));
}
