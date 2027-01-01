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
		// In memory: only what the options say is looked at here, and nothing may be written.
		var state = new StateDirectory(Microsoft.Extensions.Options.Options.Create(new TessynWebOptions()));
		var accounts = new AccountStore(state, new WireJson(), tokens, seed, NullLogger<AccountStore>.Instance);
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

	private TessynWebOptions WithRegistration()
	{
		var options = Valid();
		options.Registration.Enabled = true;
		options.Registration.PublicBaseUrl = "https://tessyn.example";
		options.Registration.AdminEmail = "admin@example.test";
		options.Smtp.Host = "mail.example.test";
		options.Smtp.From = "noreply@example.test";
		options.StatePath = "state";
		return options;
	}

	[Fact]
	public void TC_WA_41_Registration_needs_a_place_to_keep_the_accounts()
	{
		var options = WithRegistration();
		options.StatePath = string.Empty;

		Assert.Contains("StatePath", Assert.Single(Validate(options)), StringComparison.Ordinal);
		options.DataProtectionKeysPath = "keys";
		Assert.Empty(Validate(options));
		options.DataProtectionKeysPath = string.Empty;
		options.Registration.Enabled = false;
		Assert.Empty(Validate(options));
	}

	[Theory]
	[InlineData("https://tessyn.example")]
	[InlineData("https://tessyn.example/")]
	[InlineData("http://localhost:5000")]
	public void Registration_with_a_proper_address_is_accepted(string url)
	{
		var options = WithRegistration();
		options.Registration.PublicBaseUrl = url;

		Assert.Empty(Validate(options));
	}

	[Theory]
	[InlineData("")]
	[InlineData("http://tessyn.example")]
	[InlineData("https://tessyn.example/app")]
	[InlineData("tessyn.example")]
	[InlineData("https://tessyn.example/?a=1")]
	public void Registration_needs_a_public_https_address_without_a_path(string url)
	{
		var options = WithRegistration();
		options.Registration.PublicBaseUrl = url;

		Assert.Contains("Registration:PublicBaseUrl", Assert.Single(Validate(options)), StringComparison.Ordinal);
	}

	[Fact]
	public void Registration_needs_an_administrator_address_and_mail()
	{
		var options = WithRegistration();
		options.Registration.AdminEmail = "nobody";
		options.Smtp.Host = string.Empty;

		var problems = Validate(options);

		Assert.Equal(2, problems.Count);
		options.Smtp.PickupDirectory = "mail";
		Assert.Single(Validate(options));
	}

	[Fact]
	public void The_implicit_TLS_port_is_refused_with_a_hint()
	{
		var options = WithRegistration();
		options.Smtp.Port = 465;

		Assert.Contains("587", Assert.Single(Validate(options)), StringComparison.Ordinal);
	}

	[Fact]
	public void Closed_registration_checks_none_of_it()
	{
		var options = WithRegistration();
		options.Registration.Enabled = false;
		options.Registration.PublicBaseUrl = "nonsense";
		options.Smtp.Port = 465;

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
