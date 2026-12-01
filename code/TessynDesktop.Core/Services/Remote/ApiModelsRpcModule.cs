using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using TessynDesktop.Models.Remote;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Services;

/// <summary>
/// <c>apiKeys.list</c>, <c>apiKeys.set</c>, <c>apiKeys.delete</c>, <c>apiModels.list</c>, <c>apiModels.save</c>, <c>apiModels.delete</c> and <c>apiModels.test</c>
/// (FR.34.5) over <see cref="IApiKeyStore"/> and <see cref="IApiModelRegistry"/>. Loopback only. A key value arrives only in <c>apiKeys.set</c>; no result,
/// event or error text repeats one, and nothing here logs a parameter.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class ApiModelsRpcModule : IRemoteRpcModule
{
	private readonly IApiKeyStore _keys;
	private readonly IApiModelRegistry _registry;
	private readonly IRemoteEventBus? _bus;
	private readonly IApiModelTester? _tester;

	/// <param name="tester">Worker C's gateway implementation; until it is registered, <c>apiModels.test</c> answers "Test is not available".</param>
	public ApiModelsRpcModule(IApiKeyStore keys, IApiModelRegistry registry, IRemoteEventBus? bus = null, IApiModelTester? tester = null)
	{
		_keys     = keys;
		_registry = registry;
		_bus      = bus;
		_tester   = tester;
	}

	/// <inheritdoc />
	public void Register(TdcpMethodRegistry methods)
	{
		methods.AddSync(RemoteProtocol.ApiModelsApi.KeysListMethod, _ => ListKeys(), remoteCallable: false);
		methods.AddSync(RemoteProtocol.ApiModelsApi.KeysSetMethod, SetKey, remoteCallable: false);
		methods.AddSync(RemoteProtocol.ApiModelsApi.KeysDeleteMethod, DeleteKey, remoteCallable: false);
		methods.AddSync(RemoteProtocol.ApiModelsApi.ModelsListMethod, _ => ListModels(), remoteCallable: false);
		methods.AddSync(RemoteProtocol.ApiModelsApi.ModelsSaveMethod, SaveModel, remoteCallable: false);
		methods.AddSync(RemoteProtocol.ApiModelsApi.ModelsDeleteMethod, DeleteModel, remoteCallable: false);
		methods.Add(RemoteProtocol.ApiModelsApi.ModelsTestMethod, TestAsync, remoteCallable: false);
	}

	// ---- keys ----

	private ApiKeysListResult ListKeys()
	{
		var models = _registry.GetAll();
		var keys = _keys.ListNames()
			.Select(name => new ApiKeyInfoDto(name, models
				.Where(m => string.Equals(m.ApiKeyName, name, StringComparison.OrdinalIgnoreCase))
				.Select(m => m.Id).ToList()))
			.ToList();
		return new ApiKeysListResult(keys);
	}

	private object? SetKey(JsonNode? @params)
	{
		var name  = TdcpParams.RequireString(@params, "name");
		var value = ApiKeyRules.NormalizeValue(TdcpParams.RequireString(@params, "value"));

		// The messages name the rule, never the value.
		if (!ApiKeyRules.IsValidName(name))
			throw new TdcpInvalidParamsException("'name': " + Constants.ApiModels.KeyNameInvalidMessage);
		if (!ApiKeyRules.IsValidValue(value))
			throw new TdcpInvalidParamsException("'value': " + Constants.ApiModels.KeyValueInvalidMessage);

		_keys.Save(name, value);
		Publish(RemoteProtocol.ApiModelsApi.ChangedReasonKeys, catalogChanged: false);

		// The store keeps the casing the key was first stored with.
		return new ApiKeySetResult(_keys.ListNames().FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) ?? name);
	}

	private object? DeleteKey(JsonNode? @params)
	{
		var name = TdcpParams.RequireString(@params, "name");

		var users = _registry.UsingKey(name);
		if (users.Count > 0)
			throw new TdcpInvalidParamsException(string.Format(Constants.ApiModels.KeyInUseMessageFormat, name, string.Join(", ", users.Select(m => m.DisplayName))));

		var deleted = _keys.Delete(name);
		if (deleted)
			Publish(RemoteProtocol.ApiModelsApi.ChangedReasonKeys, catalogChanged: false);
		return new ApiKeyDeleteResult(deleted);
	}

	// ---- models ----

	private ApiModelsListResult ListModels() => new(_registry.GetAll().Select(ToDto).ToList());

	private object? SaveModel(JsonNode? @params)
	{
		var definition = ReadModel(@params);
		ApiModelDefinition saved;
		try
		{
			saved = _registry.Save(definition);
		}
		catch (ApiModelValidationException ex)
		{
			throw Invalid(ex);
		}

		Publish(RemoteProtocol.ApiModelsApi.ChangedReasonModels, catalogChanged: true);
		return ToDto(saved);
	}

	private object? DeleteModel(JsonNode? @params)
	{
		var deleted = _registry.Delete(TdcpParams.RequireString(@params, "id"));
		if (deleted)
			Publish(RemoteProtocol.ApiModelsApi.ChangedReasonModels, catalogChanged: true);
		return new ApiModelDeleteResult(deleted);
	}

	private async Task<object?> TestAsync(JsonNode? @params, CancellationToken cancellationToken)
	{
		if (_tester == null)
			throw new TdcpException("Test is not available");

		var result = await _tester.TestAsync(ReadModel(@params), cancellationToken).ConfigureAwait(false);
		return new ApiModelTestResultDto((ApiModelTestOutcomeDto)(int)result.Outcome, result.Detail, (long)result.Elapsed.TotalMilliseconds);
	}

	// ---- mapping ----

	private static ApiModelDefinition ReadModel(JsonNode? @params)
	{
		if (TdcpParams.Find(@params, "model") is not { } node)
			throw new TdcpInvalidParamsException("'model' is required");

		var dto = SettingsPatchReader.Read<ApiModelDto>(node, "model");
		return new ApiModelDefinition
		{
			Id              = dto.Id ?? string.Empty,
			DisplayName     = dto.DisplayName ?? string.Empty,
			EndpointUrl     = dto.EndpointUrl ?? string.Empty,
			ModelName       = dto.ModelName ?? string.Empty,
			ApiKeyName      = dto.ApiKeyName ?? string.Empty,
			Type            = dto.Type == ApiModelTypeDto.Anthropic ? ApiModelType.Anthropic : ApiModelType.OpenAI,
			TypeSetByUser   = dto.TypeSetByUser,
			Tier            = dto.Tier,
			ContextWindow   = dto.ContextWindow,
			MaxOutputTokens = dto.MaxOutputTokens,
			SupportsVision  = dto.SupportsVision,
			SupportsReasoning = dto.SupportsReasoning,
			EchoReasoning   = dto.EchoReasoning,
		};
	}

	private ApiModelDto ToDto(ApiModelDefinition m) => new(
		m.Id, m.DisplayName, m.EndpointUrl, m.ModelName, m.ApiKeyName,
		m.Type == ApiModelType.Anthropic ? ApiModelTypeDto.Anthropic : ApiModelTypeDto.OpenAI,
		m.TypeSetByUser, m.Tier, m.ContextWindow, m.MaxOutputTokens, m.SupportsVision, m.SupportsReasoning, m.EchoReasoning,
		_registry.HasKey(m));

	private static TdcpInvalidParamsException Invalid(ApiModelValidationException ex)
	{
		var member = ex.Member.Length == 0 ? ex.Member : char.ToLowerInvariant(ex.Member[0]) + ex.Member[1..];
		return new TdcpInvalidParamsException($"'{member}': {ex.Message}");
	}

	private void Publish(string reason, bool catalogChanged)
	{
		_bus?.Publish(RemoteProtocol.ApiModelsApi.ChangedEvent, new ApiModelsChangedPayload(reason));
		if (catalogChanged)
			_bus?.Publish(RemoteProtocol.ModelsApi.CatalogChangedEvent, new { });
	}
}
