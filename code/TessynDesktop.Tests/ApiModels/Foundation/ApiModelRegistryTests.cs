using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Foundation;

/// <summary>FR.34.2 and FR.34.4: the model registry over a temp AppSettingsService.</summary>
public sealed class ApiModelRegistryTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "apireg-" + Guid.NewGuid().ToString("N"));
	private readonly AppSettingsService _settings;
	private readonly ApiKeyStore _keys;
	private readonly ApiModelRegistry _registry;

	public ApiModelRegistryTests()
	{
		_settings = new AppSettingsService(_dir);
		_keys = new ApiKeyStore(Path.Combine(_dir, "api-keys.dat"));
		_registry = new ApiModelRegistry(_settings, _keys);
	}

	public void Dispose()
	{
		try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
	}

	private static ApiModelDefinition Valid(string name = "DeepSeek Flash") => new()
	{
		DisplayName = name,
		EndpointUrl = "https://openrouter.ai/api/v1",
		ModelName = "deepseek/deepseek-v4.1-flash",
		ApiKeyName = "openrouter",
		Type = ApiModelType.OpenAI,
		Tier = 1,
	};

	private void AssertInvalid(string member, ApiModelDefinition model)
	{
		var ex = Assert.Throws<ApiModelValidationException>(() => _registry.Save(model));
		Assert.Equal(member, ex.Member);
		Assert.False(string.IsNullOrWhiteSpace(ex.Message));
		Assert.Empty(_registry.GetAll());
	}

	[Fact]
	public void A_new_definition_has_image_input_on_by_default_and_keeps_an_explicit_off()
	{
		Assert.True(new ApiModelDefinition().SupportsVision);   // FR.34.2: default on
		Assert.True(_registry.Save(Valid()).SupportsVision);
		Assert.True(_registry.Find("api:deepseek-flash")!.SupportsVision);

		var off = Valid("Text Only");
		off.SupportsVision = false;
		Assert.False(_registry.Save(off).SupportsVision);
	}

	[Fact]
	public void Create_AssignsIdFromDisplayName_AndPersists()
	{
		var saved = _registry.Save(Valid());
		Assert.Equal("api:deepseek-flash", saved.Id);
		Assert.True(saved.SupportsReasoning);

		var reloaded = new AppSettingsService(_dir);
		reloaded.Load();
		var m = Assert.Single(reloaded.Settings.ApiModels);
		Assert.Equal("api:deepseek-flash", m.Id);
		Assert.Equal("DeepSeek Flash", m.DisplayName);
		Assert.Equal(1, m.Tier);
		Assert.Equal(ApiModelType.OpenAI, m.Type);
	}

	[Fact]
	public void IdCollision_AppendsSuffixes()
	{
		var a = _registry.Save(Valid("My Model"));
		var b = _registry.Save(Valid("my-model"));
		var c = _registry.Save(Valid("MY  MODEL!"));
		Assert.Equal("api:my-model", a.Id);
		Assert.Equal("api:my-model-2", b.Id);
		Assert.Equal("api:my-model-3", c.Id);
	}

	[Fact]
	public void DeletedId_IsNeverReusedInThisProcess()
	{
		var a = _registry.Save(Valid("Alpha"));
		Assert.True(_registry.Delete(a.Id));
		var again = _registry.Save(Valid("Alpha"));
		Assert.Equal("api:alpha-2", again.Id);
	}

	[Fact]
	public void Update_KeepsIdEvenWhenRenamed()
	{
		var saved = _registry.Save(Valid("Alpha"));
		saved.DisplayName = "Totally Different";
		saved.Tier = 3;
		var updated = _registry.Save(saved);
		Assert.Equal("api:alpha", updated.Id);
		Assert.Equal("Totally Different", updated.DisplayName);
		Assert.Single(_registry.GetAll());
		Assert.Equal(3, _registry.Find("api:alpha")!.Tier);
	}

	[Fact]
	public void Update_WithOwnDisplayName_IsNotADuplicate()
	{
		var saved = _registry.Save(Valid("Alpha"));
		saved.ModelName = "other";
		Assert.Equal("other", _registry.Save(saved).ModelName);
	}

	[Fact]
	public void Update_UnknownId_Throws()
	{
		var m = Valid();
		m.Id = "api:ghost";
		var ex = Assert.Throws<ApiModelValidationException>(() => _registry.Save(m));
		Assert.Equal(nameof(ApiModelDefinition.Id), ex.Member);
	}

	[Fact]
	public void Find_IsCaseInsensitive_AndResultsAreClones()
	{
		var saved = _registry.Save(Valid());
		var found = _registry.Find("API:DEEPSEEK-FLASH")!;
		Assert.Equal(saved.Id, found.Id);
		found.DisplayName = "mutated";
		saved.DisplayName = "mutated too";
		Assert.Equal("DeepSeek Flash", _registry.Find("api:deepseek-flash")!.DisplayName);
		_registry.GetAll()[0].DisplayName = "x";
		Assert.Equal("DeepSeek Flash", _registry.GetAll()[0].DisplayName);
		Assert.Null(_registry.Find(null));
		Assert.Null(_registry.Find(""));
		Assert.Null(_registry.Find("api:none"));
	}

	[Fact]
	public void Delete_RemovesAndReportsUnknown()
	{
		var saved = _registry.Save(Valid());
		Assert.True(_registry.Delete(saved.Id.ToUpperInvariant()));
		Assert.False(_registry.Delete(saved.Id));
		Assert.False(_registry.Delete(""));
		Assert.Empty(_registry.GetAll());
	}

	[Fact]
	public void Changed_RaisedAfterSaveAndDelete_OutsideTheLock()
	{
		var count = 0;
		var lockFree = true;
		_registry.Changed += (_, _) =>
		{
			count++;
			// Another thread can take the settings lock while the event runs, so the event is raised outside it.
			lockFree &= Task.Run(() => { lock (_settings.SyncRoot) { return true; } }).Wait(TimeSpan.FromSeconds(2));
		};
		var saved = _registry.Save(Valid());
		_registry.Save(saved);
		_registry.Delete(saved.Id);
		_registry.Delete(saved.Id); // unknown: no event
		Assert.Equal(3, count);
		Assert.True(lockFree);
	}

	[Fact]
	public void FailedSave_DoesNotRaiseChanged()
	{
		var count = 0;
		_registry.Changed += (_, _) => count++;
		Assert.Throws<ApiModelValidationException>(() => _registry.Save(new ApiModelDefinition()));
		Assert.Equal(0, count);
	}

	[Fact]
	public void HasKey_ReflectsTheKeyStore_AndSaveDoesNotRequireTheKey()
	{
		var saved = _registry.Save(Valid()); // key "openrouter" is not stored yet
		Assert.False(_registry.HasKey(saved));
		_keys.Save("openrouter", "sk-test-1");
		Assert.True(_registry.HasKey(saved));
		_keys.Delete("openrouter");
		Assert.False(_registry.HasKey(saved));
	}

	[Fact]
	public void UsingKey_ListsModelsByKeyName_CaseInsensitively()
	{
		_registry.Save(Valid("One"));
		var two = Valid("Two");
		two.ApiKeyName = "other";
		_registry.Save(two);
		_registry.Save(Valid("Three"));

		Assert.Equal(["One", "Three"], _registry.UsingKey("OPENROUTER").Select(m => m.DisplayName).OrderBy(n => n).ToArray());
		Assert.Equal(["Two"], _registry.UsingKey("other").Select(m => m.DisplayName).ToArray());
		Assert.Empty(_registry.UsingKey("none"));
	}

	[Fact]
	public void DefaultsRoundtrip_AllMembers()
	{
		var m = Valid();
		m.ContextWindow = 1_000_000;
		m.MaxOutputTokens = 64_000;
		m.SupportsVision = true;
		m.SupportsReasoning = false;
		m.EchoReasoning = true;
		m.TypeSetByUser = true;
		var saved = _registry.Save(m);
		Assert.Equal(1_000_000, saved.ContextWindow);
		Assert.Equal(64_000, saved.MaxOutputTokens);
		Assert.True(saved.SupportsVision);
		Assert.False(saved.SupportsReasoning);
		Assert.True(saved.EchoReasoning);
		Assert.True(saved.TypeSetByUser);

		var reloaded = new AppSettingsService(_dir);
		reloaded.Load();
		var r = reloaded.Settings.ApiModels.Single();
		Assert.Equal(1_000_000, r.ContextWindow);
		Assert.False(r.SupportsReasoning);
		Assert.True(r.EchoReasoning);
	}

	[Fact]
	public void EchoReasoning_IsDroppedForAnthropicType()
	{
		var m = Valid();
		m.Type = ApiModelType.Anthropic;
		m.EchoReasoning = true;
		Assert.False(_registry.Save(m).EchoReasoning);
	}

	[Fact]
	public void Validation_DisplayName()
	{
		var m = Valid(); m.DisplayName = "   ";
		AssertInvalid(nameof(ApiModelDefinition.DisplayName), m);
		m = Valid(); m.DisplayName = new string('a', 61);
		AssertInvalid(nameof(ApiModelDefinition.DisplayName), m);
		_registry.Save(Valid(new string('a', 60)));
	}

	[Fact]
	public void Validation_DisplayName_UniqueCaseInsensitively()
	{
		_registry.Save(Valid("Alpha"));
		var ex = Assert.Throws<ApiModelValidationException>(() => _registry.Save(Valid("ALPHA")));
		Assert.Equal(nameof(ApiModelDefinition.DisplayName), ex.Member);
	}

	[Theory]
	[InlineData("")]
	[InlineData("not a url")]
	[InlineData("http://example.com/v1")]
	[InlineData("ftp://example.com")]
	public void Validation_EndpointUrl(string url)
	{
		var m = Valid(); m.EndpointUrl = url;
		AssertInvalid(nameof(ApiModelDefinition.EndpointUrl), m);
	}

	[Fact]
	public void Validation_EndpointUrl_AllowsLoopbackHttp()
	{
		var m = Valid(); m.EndpointUrl = "http://localhost:11434";
		Assert.Equal("http://localhost:11434", _registry.Save(m).EndpointUrl);
	}

	[Fact]
	public void Validation_ModelName()
	{
		var m = Valid(); m.ModelName = " ";
		AssertInvalid(nameof(ApiModelDefinition.ModelName), m);
	}

	[Theory]
	[InlineData("")]
	[InlineData("bad/name")]
	public void Validation_ApiKeyName(string key)
	{
		var m = Valid(); m.ApiKeyName = key;
		AssertInvalid(nameof(ApiModelDefinition.ApiKeyName), m);
	}

	[Theory]
	[InlineData(null)]
	[InlineData(-1)]
	[InlineData(5)]
	public void Validation_Tier_RequiredAndInRange(int? tier)
	{
		var m = Valid(); m.Tier = tier;
		AssertInvalid(nameof(ApiModelDefinition.Tier), m);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(4)]
	public void Validation_Tier_Bounds(int tier)
	{
		var m = Valid(); m.Tier = tier;
		Assert.Equal(tier, _registry.Save(m).Tier);
	}

	[Theory]
	[InlineData(999)]
	[InlineData(10_000_001)]
	[InlineData(0)]
	public void Validation_ContextWindow(int value)
	{
		var m = Valid(); m.ContextWindow = value;
		AssertInvalid(nameof(ApiModelDefinition.ContextWindow), m);
	}

	[Theory]
	[InlineData(1_000)]
	[InlineData(10_000_000)]
	public void Validation_ContextWindow_Bounds(int value)
	{
		var m = Valid(); m.ContextWindow = value;
		Assert.Equal(value, _registry.Save(m).ContextWindow);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1_000_001)]
	public void Validation_MaxOutputTokens(int value)
	{
		var m = Valid(); m.MaxOutputTokens = value;
		AssertInvalid(nameof(ApiModelDefinition.MaxOutputTokens), m);
	}

	[Theory]
	[InlineData(1)]
	[InlineData(1_000_000)]
	public void Validation_MaxOutputTokens_Bounds(int value)
	{
		var m = Valid(); m.MaxOutputTokens = value;
		Assert.Equal(value, _registry.Save(m).MaxOutputTokens);
	}

	[Fact]
	public void Validation_InvalidType()
	{
		var m = Valid(); m.Type = (ApiModelType)99;
		AssertInvalid(nameof(ApiModelDefinition.Type), m);
	}

	[Fact]
	public void ConcurrentSaves_AllGetDistinctIds()
	{
		// Names differ but slugify the same ("Model-1" and "Model 1"), so ids must be disambiguated under concurrency.
		Parallel.For(0, 30, i => _registry.Save(Valid(i % 2 == 0 ? "Model " + i : "Model-" + i)));
		var ids = _registry.GetAll().Select(m => m.Id).ToList();
		Assert.Equal(30, ids.Count);
		Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
	}
}
