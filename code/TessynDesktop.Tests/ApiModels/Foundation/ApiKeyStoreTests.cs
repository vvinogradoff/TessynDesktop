using System.Security.Cryptography;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Foundation;

/// <summary>FR.34.4: the DPAPI key store.</summary>
public sealed class ApiKeyStoreTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "apikeys-" + Guid.NewGuid().ToString("N"));
	private string FilePath => Path.Combine(_dir, "api-keys.dat");

	public void Dispose()
	{
		try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
	}

	[Fact]
	public void Roundtrip_PersistsAcrossInstances()
	{
		var store = new ApiKeyStore(FilePath);
		store.Save("openrouter", "sk-test-abc");
		store.Save("deep seek.1_x-y", "sk-test-def");

		var reloaded = new ApiKeyStore(FilePath);
		Assert.Equal(["deep seek.1_x-y", "openrouter"], reloaded.ListNames());
		Assert.Equal("sk-test-abc", reloaded.Load("openrouter"));
		Assert.True(reloaded.Exists("openrouter"));
		Assert.False(reloaded.Exists("nope"));
		Assert.Null(reloaded.Load("nope"));
	}

	[Fact]
	public void File_IsEncrypted_NotPlainText()
	{
		new ApiKeyStore(FilePath).Save("k", "sk-test-secret-value");
		var bytes = File.ReadAllBytes(FilePath);
		Assert.DoesNotContain("sk-test-secret-value", System.Text.Encoding.UTF8.GetString(bytes));
		Assert.False(File.Exists(FilePath + ".tmp"));
	}

	[Fact]
	public void Names_AreCaseInsensitivelyUnique_ReplaceKeepsFirstCasing()
	{
		var store = new ApiKeyStore(FilePath);
		store.Save("OpenRouter", "one");
		store.Save("openrouter", "two");
		Assert.Equal(["OpenRouter"], store.ListNames());
		Assert.Equal("two", store.Load("OPENROUTER"));
		Assert.True(store.Exists("openROUTER"));
	}

	[Fact]
	public void Value_IsTrimmed()
	{
		var store = new ApiKeyStore(FilePath);
		store.Save("k", "  sk-test-1 \r\n");
		Assert.Equal("sk-test-1", store.Load("k"));
	}

	[Theory]
	[InlineData("")]
	[InlineData(" lead")]
	[InlineData("trail ")]
	[InlineData("bad/name")]
	[InlineData("bad:name")]
	[InlineData("tab\tname")]
	public void InvalidName_Throws(string name)
		=> Assert.Throws<ArgumentException>(() => new ApiKeyStore(FilePath).Save(name, "sk-test"));

	[Fact]
	public void NameLength_Limit64()
	{
		var store = new ApiKeyStore(FilePath);
		store.Save(new string('a', 64), "v");
		Assert.Throws<ArgumentException>(() => store.Save(new string('a', 65), "v"));
	}

	[Theory]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("two\nlines")]
	[InlineData("two\rlines")]
	public void InvalidValue_Throws(string value)
		=> Assert.Throws<ArgumentException>(() => new ApiKeyStore(FilePath).Save("k", value));

	[Fact]
	public void ValueLength_Limit8192()
	{
		var store = new ApiKeyStore(FilePath);
		store.Save("k", new string('x', 8192));
		Assert.Throws<ArgumentException>(() => store.Save("k", new string('x', 8193)));
	}

	[Fact]
	public void ErrorMessage_NeverContainsTheValue()
	{
		var store = new ApiKeyStore(FilePath);
		const string secret = "sk-test-SECRET\nINVALID";
		var ex = Assert.Throws<ArgumentException>(() => store.Save("k", secret));
		Assert.DoesNotContain("SECRET", ex.Message);
		Assert.DoesNotContain("SECRET", ex.ToString());

		var tooLong = "sk-test-" + new string('Z', 9000);
		var ex2 = Assert.Throws<ArgumentException>(() => store.Save("k", tooLong));
		Assert.DoesNotContain("ZZZ", ex2.Message);

		var ex3 = Assert.Throws<ArgumentException>(() => store.Save("bad/name", "sk-test-SECRET2"));
		Assert.DoesNotContain("SECRET2", ex3.Message);
	}

	[Fact]
	public void CorruptFile_LoadsEmpty_AndNextSaveRecovers()
	{
		Directory.CreateDirectory(_dir);
		File.WriteAllBytes(FilePath, [1, 2, 3, 4, 5]);
		var store = new ApiKeyStore(FilePath);
		Assert.Empty(store.ListNames());
		Assert.Null(store.Load("k"));

		store.Save("k", "v");
		Assert.Equal("v", store.Load("k"));
	}

	[Fact]
	public void ValidDpapiButNotJson_LoadsEmpty()
	{
		Directory.CreateDirectory(_dir);
		var blob = ProtectedData.Protect("not json"u8.ToArray(), null, DataProtectionScope.CurrentUser);
		File.WriteAllBytes(FilePath, blob);
		Assert.Empty(new ApiKeyStore(FilePath).ListNames());
	}

	[Fact]
	public void Delete_RemovesKey()
	{
		var store = new ApiKeyStore(FilePath);
		store.Save("a", "1");
		store.Save("b", "2");
		Assert.True(store.Delete("A"));
		Assert.False(store.Delete("a"));
		Assert.Equal(["b"], store.ListNames());
		Assert.Equal(["b"], new ApiKeyStore(FilePath).ListNames());
	}

	[Fact]
	public void MissingFile_IsEmpty()
	{
		var store = new ApiKeyStore(FilePath);
		Assert.Empty(store.ListNames());
		Assert.False(store.Delete("x"));
	}

	[Fact]
	public void ConcurrentSaves_KeepEveryKey()
	{
		var store = new ApiKeyStore(FilePath);
		Parallel.For(0, 20, i => store.Save("key" + i, "v" + i));
		Assert.Equal(20, store.ListNames().Count);
	}
}
