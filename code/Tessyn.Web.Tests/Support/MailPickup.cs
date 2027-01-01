using System.Text;
using System.Text.RegularExpressions;

namespace Tessyn.Web.Tests.Support;

/// <summary>Reads the .eml files of the pickup folder and decodes them.</summary>
/// <remarks>Created by Claude</remarks>
public sealed partial class MailPickup
{
	private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

	private readonly string _directory;
	private readonly Dictionary<string, ReceivedMail> _read = new();

	public MailPickup(string directory)
	{
		_directory = directory;
	}

	/// <summary>Every mail written so far.</summary>
	public IReadOnlyList<ReceivedMail> All()
	{
		if (!Directory.Exists(_directory))
			return [];

		foreach (var file in Directory.GetFiles(_directory, "*.eml"))
		{
			if (_read.ContainsKey(file))
				continue;

			try
			{
				// FileShare.Read fails while the server still writes the file, so a half-written mail is never parsed.
				using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
				using var reader = new StreamReader(stream, Encoding.UTF8);
				_read[file] = Parse(reader.ReadToEnd());
			}
			catch (IOException)
			{
				// Next look.
			}
		}

		return [.. _read.Values];
	}

	public IReadOnlyList<ReceivedMail> To(string address)
	{
		return All().Where(m => string.Equals(m.To, address, StringComparison.OrdinalIgnoreCase)).ToList();
	}

	/// <summary>Waits until that many mails with this subject have gone to the address and returns them.</summary>
	public async Task<IReadOnlyList<ReceivedMail>> WaitForAsync(string address, string subject, int count = 1)
	{
		var until = DateTime.UtcNow + Deadline;
		while (true)
		{
			var found = To(address).Where(m => m.Subject == subject).ToList();
			if (found.Count >= count)
				return found;

			if (DateTime.UtcNow > until)
				throw new TimeoutException($"Expected {count} mail(s) '{subject}' to {address}; got: {string.Join(" | ", All().Select(m => m.To + ": " + m.Subject))}");

			await Task.Delay(20);
		}
	}

	private static ReceivedMail Parse(string eml)
	{
		var text = eml.ReplaceLineEndings("\n");
		var split = text.IndexOf("\n\n", StringComparison.Ordinal);
		var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var line in Folding().Replace(text[..split], " ").Split('\n'))
		{
			var colon = line.IndexOf(':');
			headers[line[..colon]] = line[(colon + 1)..].Trim();
		}

		var raw = text[(split + 2)..];
		var encoding = headers.GetValueOrDefault("Content-Transfer-Encoding", string.Empty).ToLowerInvariant();
		var body = encoding switch
		{
			"base64" => Encoding.UTF8.GetString(Convert.FromBase64String(raw.Replace("\n", string.Empty))),
			"quoted-printable" => Encoding.UTF8.GetString(Unquote(raw)),
			_ => raw,
		};
		return new ReceivedMail(headers["To"], DecodeWords(headers["Subject"]), body.ReplaceLineEndings("\n").TrimEnd('\n'), headers);
	}

	private static byte[] Unquote(string text)
	{
		var joined = text.Replace("=\n", string.Empty);
		var bytes = new List<byte>(joined.Length);
		for (var i = 0; i < joined.Length; i++)
		{
			if (joined[i] == '=' && i + 2 < joined.Length)
			{
				bytes.Add(Convert.ToByte(joined.Substring(i + 1, 2), 16));
				i += 2;
				continue;
			}

			bytes.Add((byte)joined[i]);
		}

		return [.. bytes];
	}

	private static string DecodeWords(string header)
	{
		return EncodedWord().Replace(AdjacentWords().Replace(header, "?==?"), match => Encoding.UTF8.GetString(match.Groups[1].Value.ToUpperInvariant() == "B"
			? Convert.FromBase64String(match.Groups[2].Value)
			: Unquote(match.Groups[2].Value.Replace('_', ' '))));
	}

	[GeneratedRegex("\\n[ \\t]+")]
	private static partial Regex Folding();

	[GeneratedRegex("\\?=\\s+=\\?")]
	private static partial Regex AdjacentWords();

	[GeneratedRegex("=\\?utf-8\\?([bq])\\?(.*?)\\?=", RegexOptions.IgnoreCase)]
	private static partial Regex EncodedWord();
}
