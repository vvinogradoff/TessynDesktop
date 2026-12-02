using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Foundation;

/// <summary>FR.34.14: gateway tokens.</summary>
public class ApiGatewayTokenRegistryTests
{
	private readonly ApiGatewayTokenRegistry _registry = new();

	[Fact]
	public void Mint_IsBase64Url_32Bytes()
	{
		var token = _registry.Mint("node", "api:x");
		Assert.Equal(43, token.Length);
		Assert.Matches("^[A-Za-z0-9_-]+$", token);
	}

	[Fact]
	public void Mint_IsUnique()
	{
		var tokens = Enumerable.Range(0, 500).Select(_ => _registry.Mint("n", "api:x")).ToHashSet();
		Assert.Equal(500, tokens.Count);
	}

	[Fact]
	public void Validate_ReturnsTheBoundNodeAndModel()
	{
		var a = _registry.Mint("node-a", "api:one");
		var b = _registry.Mint("node-b", "api:two");
		Assert.Equal(new ApiGatewayGrant("node-a", "api:one"), _registry.Validate(a));
		Assert.Equal(new ApiGatewayGrant("node-b", "api:two"), _registry.Validate(b));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("nope")]
	public void Validate_UnknownOrEmpty_IsNull(string? token) => Assert.Null(_registry.Validate(token));

	[Fact]
	public void Validate_TooLongToken_IsNull() => Assert.Null(_registry.Validate(new string('a', 10_000)));

	[Fact]
	public void Validate_AlteredToken_IsNull()
	{
		var token = _registry.Mint("n", "api:x");
		var altered = token[..^1] + (token[^1] == 'A' ? 'B' : 'A');
		Assert.Null(_registry.Validate(altered));
	}

	[Fact]
	public void Revoke_InvalidatesOnlyThatToken()
	{
		var a = _registry.Mint("n", "api:x");
		var b = _registry.Mint("n", "api:x");
		_registry.Revoke(a);
		Assert.Null(_registry.Validate(a));
		Assert.NotNull(_registry.Validate(b));
		_registry.Revoke("never-minted");
		_registry.Revoke(null!);
	}

	[Fact]
	public void Mint_RejectsEmptyBinding()
	{
		Assert.Throws<ArgumentException>(() => _registry.Mint("", "api:x"));
		Assert.Throws<ArgumentException>(() => _registry.Mint("n", ""));
	}

	[Fact]
	public void ConcurrentUse_IsSafe()
	{
		var errors = 0;
		Parallel.For(0, 200, i =>
		{
			var token = _registry.Mint("node" + i, "api:m" + i);
			var grant = _registry.Validate(token);
			if (grant is null || grant.NodeId != "node" + i || grant.ModelId != "api:m" + i)
				Interlocked.Increment(ref errors);
			_registry.Revoke(token);
			if (_registry.Validate(token) is not null)
				Interlocked.Increment(ref errors);
		});
		Assert.Equal(0, errors);
	}
}
