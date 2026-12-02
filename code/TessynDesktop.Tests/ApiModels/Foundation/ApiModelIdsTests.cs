using System.Text.Json;
using TessynDesktop.Models;
using TessynDesktop.Services;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Foundation;

/// <summary>FR.34.2 slugs and the id prefix; the "api" wire value of FR.34.9.</summary>
public class ApiModelIdsTests
{
	[Theory]
	[InlineData("DeepSeek V4.1 Flash", "deepseek-v4-1-flash")]
	[InlineData("  --Hello   World!!  ", "hello-world")]
	[InlineData("Ünï", "n")]
	[InlineData("a_b__c", "a-b-c")]
	[InlineData("", "model")]
	[InlineData("!!!", "model")]
	[InlineData("日本語", "model")]
	public void MakeSlug(string name, string expected) => Assert.Equal(expected, ApiModelIds.MakeSlug(name));

	[Fact]
	public void MakeSlug_Caps40AndTrimsTrailingDash()
	{
		var slug = ApiModelIds.MakeSlug(new string('a', 39) + " bbb");
		Assert.Equal(new string('a', 39), slug);
		Assert.Equal(40, ApiModelIds.MakeSlug(new string('x', 100)).Length);
	}

	[Theory]
	[InlineData("api:x", true)]
	[InlineData("API:x", true)]
	[InlineData("Api:", true)]
	[InlineData("apix", false)]
	[InlineData("gpt-5", false)]
	[InlineData("", false)]
	[InlineData(null, false)]
	public void IsApiModelId(string? id, bool expected) => Assert.Equal(expected, ApiModelIds.IsApiModelId(id));

	[Fact]
	public void ModelProviderApi_IsApiOnTheWire()
	{
		var options = TdcpJsonOptions.Default;
		Assert.Equal("\"api\"", JsonSerializer.Serialize(ModelProvider.Api, options));
		Assert.Equal(ModelProvider.Api, JsonSerializer.Deserialize<ModelProvider>("\"api\"", options));
	}

	[Fact]
	public void ConstantsMatchFr34()
	{
		Assert.Equal("api:", Constants.ApiModels.IdPrefix);
		Assert.Equal("/api-models/", Constants.ApiModels.GatewayPathPrefix);
		Assert.Equal("api-keys.dat", Constants.ApiModels.KeyFileName);
		Assert.Equal(TimeSpan.FromSeconds(30), Constants.ApiModels.ConnectTimeout);
		Assert.Equal(TimeSpan.FromSeconds(300), Constants.ApiModels.IdleTimeout);
	}

	[Fact]
	public void AppSettingsWithoutApiModels_LoadsEmpty()
	{
		var model = JsonSerializer.Deserialize<AppSettingsModel>("{}")!;
		Assert.NotNull(model.ApiModels);
		Assert.Empty(model.ApiModels);
		Assert.Null(new DirectoryNodeModel { Path = "x" }.ApiToolProfile);
	}
}
