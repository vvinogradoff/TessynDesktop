using Microsoft.Extensions.Logging.Abstractions;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Hosting;
using Tessyn.Web.Link;
using Tessyn.Web.Options;
using Tessyn.Web.Tests.Support;

namespace Tessyn.Web.Tests;

/// <summary>TC.WA.40: the accounts file: seeding, later starts, persistence, uniqueness, a damaged file and the backup (FR.37.41, FR.37.43).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountStoreTests : IDisposable
{
	private const string AdminEmail = "Owner@Example.test";
	private readonly string _root = Path.Combine(Path.GetTempPath(), "tessyn-web-tests-accounts-" + Guid.NewGuid().ToString("N"));
	private readonly SecretTokens _tokens = new();

	private string AccountsPath => Path.Combine(_root, Constants.Accounts.FileName);

	private AccountStore Create(Action<TessynWebOptions>? configure = null)
	{
		var value = new TessynWebOptions
		{
			Auth = { Email = AdminEmail, PasswordHash = TessynWebFactory.HashFor("owner password") },
			Link = { TokenSha256 = _tokens.HashOf("owner-link").ToUpperInvariant() },
			StatePath = _root,
		};
		configure?.Invoke(value);
		var options = Microsoft.Extensions.Options.Options.Create(value);
		var seed = new AdministratorSeed(options, new PasswordHasher(), _tokens, TimeProvider.System);
		return new AccountStore(new StateDirectory(options), new WireJson(), _tokens, seed, NullLogger<AccountStore>.Instance);
	}

	private Account NewAccount(string email, string? linkToken = null)
	{
		return new Account
		{
			Id = Guid.NewGuid().ToString("N"),
			Email = email,
			Name = "Someone",
			Status = AccountStatus.Approved,
			Epoch = _tokens.Create(),
			LinkTokenSha256 = linkToken is null ? null : _tokens.HashOf(linkToken),
			CreatedUtc = DateTimeOffset.UtcNow,
		};
	}

	[Fact]
	public void The_first_start_makes_the_configured_login_the_administrator()
	{
		var admin = Assert.Single(Create().GetAll());

		Assert.True(admin.IsAdmin);
		Assert.Equal(AccountStatus.Approved, admin.Status);
		Assert.Equal(AdminEmail, admin.Email);
		Assert.Equal(_tokens.HashOf("owner-link"), admin.LinkTokenSha256);
	}

	[Fact]
	public void Later_starts_use_the_file_and_ignore_the_configured_login()
	{
		var first = Assert.Single(Create().GetAll());

		var again = Assert.Single(Create(o => o.Auth.Email = "other@example.test").GetAll());

		Assert.Equal(first, again);
	}

	[Fact]
	public void Without_a_usable_login_there_are_no_accounts_and_no_file()
	{
		var store = Create(o => o.Auth.PasswordHash = "plaintext");

		Assert.True(store.IsEmpty);
		Assert.Null(store.LoadProblem);
		Assert.False(File.Exists(AccountsPath));
	}

	[Fact]
	public void Changes_survive_a_restart_and_are_found_by_every_key()
	{
		var store = Create();
		var account = NewAccount("Second@Example.test", "second-link") with { MailTokenSha256 = _tokens.HashOf("mail") };

		Assert.True(store.TryAdd(account));
		var restarted = Create();

		Assert.Equal(account, restarted.Find(account.Id));
		Assert.Equal(account, restarted.FindByEmail(EmailAddress.TryParse("  sEcond@example.TEST ")!));
		Assert.Equal(account, restarted.FindByLinkToken("second-link"));
		Assert.Equal(account, restarted.FindByMailToken("mail"));
		Assert.Null(restarted.FindByLinkToken("mail"));
		Assert.Null(restarted.FindByMailToken("second-link"));
	}

	[Fact]
	public void One_address_has_one_account_however_it_is_written()
	{
		var store = Create();

		Assert.False(store.TryAdd(NewAccount("OWNER@example.TEST")));
		Assert.Single(store.GetAll());
	}

	[Fact]
	public void A_replaced_token_is_not_found_any_more()
	{
		var store = Create();
		var account = NewAccount("second@example.test", "old");
		store.TryAdd(account);

		store.Update(account.Id, a => a with { LinkTokenSha256 = _tokens.HashOf("new") });

		Assert.Null(store.FindByLinkToken("old"));
		Assert.Equal(account.Id, store.FindByLinkToken("new")!.Id);
	}

	[Fact]
	public void An_update_that_changes_nothing_writes_nothing_and_an_unknown_account_gives_null()
	{
		var store = Create();
		var admin = store.GetAll().Single();
		File.Delete(AccountsPath);

		Assert.Same(admin, store.Update(admin.Id, a => a with { Name = a.Name }));
		Assert.False(File.Exists(AccountsPath));
		Assert.Null(store.Update("unknown", a => a with { Name = "x" }));
	}

	[Fact]
	public async Task Parallel_updates_all_count()
	{
		var store = Create();
		var id = store.GetAll().Single().Id;

		await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => store.Update(id, a => a with { Name = a.Name + "x" }))));

		Assert.Equal(Constants.Accounts.AdministratorName.Length + 50, store.Find(id)!.Name.Length);
	}

	[Fact]
	public void A_removed_account_is_gone_from_the_file_and_from_its_backup()
	{
		var store = Create();
		var account = NewAccount("gone@example.test");
		store.TryAdd(account);

		Assert.True(store.Remove(account.Id));

		Assert.False(store.Remove(account.Id));
		Assert.DoesNotContain("gone@example.test", File.ReadAllText(AccountsPath), StringComparison.Ordinal);
		Assert.DoesNotContain("gone@example.test", File.ReadAllText(AccountsPath + ".bak"), StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(".bak.tmp")]
	[InlineData(".tmp")]
	public void A_removal_that_cannot_be_written_has_not_happened(string blocked)
	{
		var store = Create();
		var account = NewAccount("stays@example.test");
		store.TryAdd(account);
		// A folder where the temp file goes makes the write fail on every platform.
		Directory.CreateDirectory(AccountsPath + blocked);

		Assert.Throws<UnauthorizedAccessException>(() => store.Remove(account.Id));

		Assert.Equal(account, store.Find(account.Id));
		Assert.Equal(account, Create().Find(account.Id));
		Directory.Delete(AccountsPath + blocked);
		Assert.True(store.Remove(account.Id));
	}

	[Theory]
	[InlineData("")]
	[InlineData("{ \"version\": 1, \"accounts\": [ { \"id\": \"a\" ")]
	[InlineData("{ \"version\": 1, \"accounts\": [ { \"id\": \"a\" } ] }")]
	[InlineData("{ \"version\": 2, \"accounts\": [] }")]
	[InlineData("null")]
	public void A_damaged_file_is_reported_and_never_replaced(string content)
	{
		Directory.CreateDirectory(_root);
		File.WriteAllText(AccountsPath, content);

		var store = Create();

		Assert.Contains(AccountsPath, store.LoadProblem, StringComparison.Ordinal);
		Assert.Contains(new TessynWebOptionsValidator(new PasswordHasher(), _tokens, store).Validate(new TessynWebOptions()), p => p == store.LoadProblem);
		Assert.Throws<InvalidOperationException>(() => store.TryAdd(NewAccount("second@example.test")));
		Assert.Equal(content, File.ReadAllText(AccountsPath));
	}

	[Fact]
	public void TC_WA_41_A_missing_file_next_to_its_backup_is_reported_and_no_new_one_is_made()
	{
		Create().TryAdd(NewAccount("someone@example.test"));
		File.Delete(AccountsPath);

		var store = Create();

		Assert.Contains(AccountsPath, store.LoadProblem, StringComparison.Ordinal);
		Assert.Empty(store.GetAll());
		Assert.False(File.Exists(AccountsPath));
		File.Move(AccountsPath + ".bak", AccountsPath);
		Assert.Null(Create().LoadProblem);
	}

	[Theory]
	[InlineData("a@b.co", true)]
	[InlineData(" First.Last+tag@sub-domain.example.org ", true)]
	[InlineData("", false)]
	[InlineData("a@b", false)]
	[InlineData("a@@b.co", false)]
	[InlineData("a b@c.co", false)]
	[InlineData("a@b.co\r\nBcc: x@y.co", false)]
	[InlineData("\"a\"@b.co", false)]
	[InlineData("a@-b.co", false)]
	[InlineData("a@b..co", false)]
	[InlineData(".a@b.co", false)]
	[InlineData("a@127.0.0.1", false)]
	[InlineData("ü@b.co", false)]
	public void Only_plain_addresses_are_accepted(string text, bool accepted)
	{
		Assert.Equal(accepted, EmailAddress.TryParse(text) is not null);
	}

	[Fact]
	public void The_decoy_hash_is_well_formed_and_costs_as_much_as_a_real_one()
	{
		Assert.True(new PasswordHasher().IsValidFormat(Constants.Pbkdf2.DecoyHash));
		Assert.Contains("$" + Constants.Pbkdf2.Iterations + "$", Constants.Pbkdf2.DecoyHash, StringComparison.Ordinal);
	}

	public void Dispose()
	{
		if (Directory.Exists(_root))
			Directory.Delete(_root, true);
	}
}
