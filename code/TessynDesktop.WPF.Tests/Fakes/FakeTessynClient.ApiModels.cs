using TessynDesktop.Client;
using TessynDesktop.Models.Remote;

namespace TessynDesktop.WPF.Tests.Fakes;

/// <summary>FR.34 members of <see cref="FakeTessynClient"/>: the API key store and the API model definitions. Scriptable and recording; no answer carries a key value, as on the wire.</summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class FakeTessynClient
{
	private readonly Dictionary<string, string> _apiKeyValues = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>The definitions <see cref="ApiModelsListAsync"/> answers (<c>HasKey</c> is computed from the stored keys); save and delete change it.</summary>
	public List<ApiModelDto> ApiModels { get; set; } = [];

	/// <summary>The stored key names (the values are not readable: write-only).</summary>
	public IReadOnlyList<string> ApiKeyNames => [.. _apiKeyValues.Keys];

	/// <summary>Every <c>apiKeys.set</c> the client sent, in order: the name and the value that went over the wire.</summary>
	public List<(string Name, string Value)> ApiKeySets { get; } = [];

	/// <summary>Every <c>apiModels.save</c> request, in order.</summary>
	public List<ApiModelDto> ApiModelSaves { get; } = [];

	/// <summary>Every <c>apiModels.delete</c> id, in order.</summary>
	public List<string> ApiModelDeletes { get; } = [];

	/// <summary>Every <c>apiModels.test</c> request, in order.</summary>
	public List<ApiModelDto> ApiModelTests { get; } = [];

	/// <summary>When set, <see cref="ApiModelsSaveAsync"/> throws it for the model with this display name.</summary>
	public Func<ApiModelDto, Exception?>? ApiModelSaveFailure { get; set; }

	/// <summary>When set, every API key and model method throws it.</summary>
	public Exception? ApiException { get; set; }

	/// <summary>What <see cref="ApiModelsTestAsync"/> answers when no <see cref="ApiModelTestBehavior"/> is set.</summary>
	public ApiModelTestResultDto ApiModelTestAnswer { get; set; } = new(ApiModelTestOutcomeDto.CallsTools, "Both requests worked.", 1500);

	/// <summary>When set, <see cref="ApiModelsTestAsync"/> awaits it instead of answering <see cref="ApiModelTestAnswer"/> at once.</summary>
	public Func<ApiModelDto, Task<ApiModelTestResultDto>>? ApiModelTestBehavior { get; set; }

	/// <summary>Stores a key as the daemon would (a test arranges the stored state with it).</summary>
	public void StoreApiKey(string name, string value) => _apiKeyValues[name] = value;

	public Task<ApiKeysListResult> ApiKeysListAsync(CancellationToken cancellationToken = default)
	{
		Record("apiKeys.list");
		ThrowIfApiFails();
		var keys = _apiKeyValues.Keys.Order(StringComparer.OrdinalIgnoreCase)
			.Select(name => new ApiKeyInfoDto(name, ApiModels.Where(m => string.Equals(m.ApiKeyName, name, StringComparison.OrdinalIgnoreCase)).Select(m => m.Id).ToList()))
			.ToList();
		return Task.FromResult(new ApiKeysListResult(keys));
	}

	public Task<ApiKeySetResult> ApiKeysSetAsync(string name, string value, CancellationToken cancellationToken = default)
	{
		Record($"apiKeys.set:{name}");
		ThrowIfApiFails();
		lock (ApiKeySets)
			ApiKeySets.Add((name, value));

		_apiKeyValues[name] = value;
		return Task.FromResult(new ApiKeySetResult(name));
	}

	public Task<ApiKeyDeleteResult> ApiKeysDeleteAsync(string name, CancellationToken cancellationToken = default)
	{
		Record($"apiKeys.delete:{name}");
		ThrowIfApiFails();
		var users = ApiModels.Where(m => string.Equals(m.ApiKeyName, name, StringComparison.OrdinalIgnoreCase)).Select(m => m.DisplayName).ToList();
		if (users.Count > 0)
			throw new TessynRpcException(RemoteProtocol.ErrorCodes.InvalidParams, $"Key '{name}' is used by: {string.Join(", ", users)}.");

		return Task.FromResult(new ApiKeyDeleteResult(_apiKeyValues.Remove(name)));
	}

	public Task<ApiModelsListResult> ApiModelsListAsync(CancellationToken cancellationToken = default)
	{
		Record("apiModels.list");
		ThrowIfApiFails();
		return Task.FromResult(new ApiModelsListResult([.. ApiModels.Select(m => m with { HasKey = _apiKeyValues.ContainsKey(m.ApiKeyName) })]));
	}

	public Task<ApiModelDto> ApiModelsSaveAsync(ApiModelDto model, CancellationToken cancellationToken = default)
	{
		Record($"apiModels.save:{(model.Id.Length == 0 ? "new" : model.Id)}");
		ThrowIfApiFails();
		lock (ApiModelSaves)
			ApiModelSaves.Add(model);

		if (ApiModelSaveFailure?.Invoke(model) is { } failure)
			throw failure;

		var id = model.Id.Length == 0 ? "api:" + new string([.. model.DisplayName.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]).Trim('-') : model.Id;
		var saved = model with { Id = id, HasKey = _apiKeyValues.ContainsKey(model.ApiKeyName) };
		var index = ApiModels.FindIndex(m => m.Id == id);
		if (index >= 0)
			ApiModels[index] = saved;
		else
			ApiModels.Add(saved);

		return Task.FromResult(saved);
	}

	public Task<ApiModelDeleteResult> ApiModelsDeleteAsync(string id, CancellationToken cancellationToken = default)
	{
		Record($"apiModels.delete:{id}");
		ThrowIfApiFails();
		lock (ApiModelDeletes)
			ApiModelDeletes.Add(id);

		return Task.FromResult(new ApiModelDeleteResult(ApiModels.RemoveAll(m => m.Id == id) > 0));
	}

	public Task<ApiModelTestResultDto> ApiModelsTestAsync(ApiModelDto model, CancellationToken cancellationToken = default)
	{
		Record("apiModels.test");
		ThrowIfApiFails();
		lock (ApiModelTests)
			ApiModelTests.Add(model);

		return ApiModelTestBehavior != null ? ApiModelTestBehavior(model) : Task.FromResult(ApiModelTestAnswer);
	}

	private void ThrowIfApiFails()
	{
		if (ApiException != null)
			throw ApiException;
	}
}
