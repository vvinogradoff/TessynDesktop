using System.Text.Json;
using Tessyn.Web.Hosting;
using Tessyn.Web.Link;

namespace Tessyn.Web.Accounts;

/// <summary>
/// The one owner of the accounts (FR.37.43): all in memory, written to the accounts file in the state directory. A change is on disk before anyone
/// sees it, and changes run one after another, so a check and the change that depends on it belong in one <see cref="Update"/>.
/// </summary>
/// <remarks>Created by Claude</remarks>
public sealed class AccountStore
{
	private readonly object _gate = new();
	private readonly StateDirectory _state;
	private readonly WireJson _json;
	private readonly SecretTokens _tokens;
	private volatile AccountIndex _index = AccountIndex.Empty;

	public AccountStore(StateDirectory state, WireJson json, SecretTokens tokens, AdministratorSeed seed, ILogger<AccountStore> logger)
	{
		_state = state;
		_json = json;
		_tokens = tokens;

		var path = state.FileFor(Constants.Accounts.FileName);
		if (path is not null && File.Exists(path))
		{
			Load(path);
			return;
		}

		// Never the case after a change that went through: a first file has no backup, and the file itself is only ever replaced.
		if (path is not null && File.Exists(StateDirectory.BackupOf(path)))
		{
			LoadProblem = string.Format(Constants.Accounts.MissingFileFormat, path);
			return;
		}

		if (seed.Create() is not { } administrator)
			return;

		Save(AccountIndex.Empty.With(administrator));
		logger.LogInformation("No accounts yet: the configured login is now the administrator's account {AccountId}", administrator.Id);
	}

	/// <summary>Why the accounts file could not be used, or null. The server must not start then: it would shut everyone out, and its next write would replace the file.</summary>
	public string? LoadProblem { get; private set; }

	public bool IsEmpty => _index.All.Count == 0;

	public IReadOnlyCollection<Account> GetAll()
	{
		return _index.All;
	}

	public Account? Find(string? id)
	{
		return id is null ? null : _index.ById(id);
	}

	public Account? FindByEmail(EmailAddress email)
	{
		return _index.ByEmailKey(email.Key);
	}

	/// <summary>The account whose desktop presents this token, whatever its status. Looked up by hash, so the comparison tells nothing about a stored token.</summary>
	public Account? FindByLinkToken(string token)
	{
		return _index.ByLinkTokenHash(_tokens.HashOf(token));
	}

	/// <summary>The account this mail link was sent to, even when the link has expired.</summary>
	public Account? FindByMailToken(string token)
	{
		return _index.ByMailTokenHash(_tokens.HashOf(token));
	}

	/// <summary>False, and nothing happens, when the address already has an account.</summary>
	public bool TryAdd(Account account)
	{
		lock (_gate)
		{
			if (_index.ByEmailKey(EmailAddress.KeyOf(account.Email)) is not null)
				return false;

			Save(_index.With(account));
			return true;
		}
	}

	/// <summary>
	/// Applies <paramref name="change"/> to the current account and returns what is stored afterwards; null when the account is gone.
	/// Return the account unchanged to change nothing (for example when a condition no longer holds). Must not call the store.
	/// </summary>
	public Account? Update(string id, Func<Account, Account> change)
	{
		lock (_gate)
		{
			if (_index.ById(id) is not { } current)
				return null;

			var next = change(current);
			if (next == current)
				return current;

			if (next.Id != id)
				throw new InvalidOperationException("An account keeps its id.");

			Save(_index.With(next));
			return next;
		}
	}

	public bool Remove(string id)
	{
		return Remove(id, _ => true);
	}

	/// <summary>Removes the account only if the condition still holds for it; checked and removed as one step. The condition must not call the store.</summary>
	public bool Remove(string id, Func<Account, bool> condition)
	{
		lock (_gate)
		{
			if (_index.ById(id) is not { } current || !condition(current))
				return false;

			Save(_index.Without(id), forgetPrevious: true);
			return true;
		}
	}

	private void Load(string path)
	{
		try
		{
			var file = JsonSerializer.Deserialize<AccountsFile>(File.ReadAllText(path), _json.Options);
			if (file is not { Version: Constants.Accounts.FileVersion, Accounts: not null })
				LoadProblem = string.Format(Constants.Accounts.UnreadableFileFormat, path, "unknown format");
			else
				_index = new AccountIndex(file.Accounts);
		}
		catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
		{
			LoadProblem = string.Format(Constants.Accounts.UnreadableFileFormat, path, ex.Message);
		}
	}

	/// <summary>
	/// The previous version stays as the backup. With <paramref name="forgetPrevious"/> it does not, because it still holds the data of someone who was
	/// removed: the backup then gets the new content, and gets it first, so that nothing has changed yet when it cannot be written.
	/// </summary>
	private void Save(AccountIndex next, bool forgetPrevious = false)
	{
		if (LoadProblem is not null)
			throw new InvalidOperationException(LoadProblem);

		var content = _json.Serialize(new AccountsFile(Constants.Accounts.FileVersion, [.. next.All]));
		if (forgetPrevious)
			_state.Write(StateDirectory.BackupOf(Constants.Accounts.FileName), content);

		_state.Write(Constants.Accounts.FileName, content, keepBackup: !forgetPrevious);
		_index = next;
	}
}
