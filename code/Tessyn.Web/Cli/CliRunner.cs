using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;

namespace Tessyn.Web.Cli;

/// <summary>Command-line verbs handled before the web host starts: hash-password and new-link-token.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class CliRunner
{
	private readonly PasswordHasher _hasher;
	private readonly SecretTokens _tokens = new();

	public CliRunner(PasswordHasher hasher)
	{
		_hasher = hasher;
	}

	/// <summary>Returns the process exit code when args name a verb, or null when the web host should start.</summary>
	public int? TryRun(string[] args, TextReader stdin, TextWriter stdout, TextWriter stderr, bool interactive)
	{
		if (args.Length == 0)
			return null;

		return args[0] switch
		{
			Constants.Cli.HashPasswordVerb => HashPassword(stdin, stdout, stderr, interactive),
			Constants.Cli.NewLinkTokenVerb => NewLinkToken(stdout),
			_ => null,
		};
	}

	private int HashPassword(TextReader stdin, TextWriter stdout, TextWriter stderr, bool interactive)
	{
		if (interactive)
			stderr.Write(Constants.Cli.PasswordPrompt);

		var password = stdin.ReadLine()?.TrimEnd('\r', '\n');
		if (string.IsNullOrEmpty(password))
		{
			stderr.WriteLine(Constants.Cli.EmptyPasswordError);
			return 1;
		}

		stdout.WriteLine(_hasher.Hash(password));
		return 0;
	}

	private int NewLinkToken(TextWriter stdout)
	{
		var token = _tokens.Create();
		stdout.WriteLine(Constants.Cli.TokenLabel + token);
		stdout.WriteLine(Constants.Cli.TokenSha256Label + _tokens.HashOf(token));
		return 0;
	}
}
