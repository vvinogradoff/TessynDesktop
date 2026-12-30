using Microsoft.Extensions.Logging.Abstractions;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Hosting;
using Tessyn.Web.Link;
using Tessyn.Web.Options;

namespace Tessyn.Web.Tests;

/// <remarks>Created by Claude</remarks>
public sealed class OptionsValidatorTests
{
	private readonly PasswordHasher _hasher = new();

	private TessynWebOptions Valid()
	{
		return new TessynWebOptions
		{
			Auth = { Email = "a@b.test", PasswordHash = _hasher.Hash("x", 1000) },
			Link = { TokenSha256 = new string('a', 64) },
		};
	}

	private IReadOnlyList<string> Validate(TessynWebOptions value)
	{
		var options = Microsoft.Extensions.Options.Options.Create(value);
		var tokens = new SecretTokens();
		var seed = new AdministratorSeed(options, _hasher, tokens, TimeProvider.System);
		var accounts = new AccountStore(new StateDirectory(options), new WireJson(), tokens, seed, NullLogger<AccountStore>.Instance);
		return new TessynWebOptionsValidator(_hasher, tokens, accounts).Validate(value);
	}

	[Fact]
	public void Valid_options_have_no_problems()
	{
		Assert.Empty(Validate(Valid()));
	}

	[Fact]
	public void The_link_token_is_optional_because_the_site_can_make_one()
	{
		var options = Valid();
		options.Link.TokenSha256 = string.Empty;

		Assert.Empty(Validate(options));
	}

	[Fact]
	public void Missing_values_are_reported_clearly()
	{
		var problems = Validate(new TessynWebOptions());

		Assert.Contains(problems, p => p.Contains("Auth:Email", StringComparison.Ordinal));
		Assert.Contains(problems, p => p.Contains("Auth:PasswordHash", StringComparison.Ordinal) && p.Contains("hash-password", StringComparison.Ordinal));
	}

	[Fact]
	public void Malformed_values_are_reported()
	{
		var options = Valid();
		options.Auth.Email = "not an address";
		options.Auth.PasswordHash = "plaintext";
		options.Link.TokenSha256 = "xyz";

		var problems = Validate(options);

		Assert.Equal(3, problems.Count);
	}

	[Fact]
	public void A_malformed_link_token_alone_is_reported_too()
	{
		var options = Valid();
		options.Link.TokenSha256 = "xyz";

		Assert.Contains("Link:TokenSha256", Assert.Single(Validate(options)), StringComparison.Ordinal);
	}
}
