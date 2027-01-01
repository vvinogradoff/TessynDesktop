namespace Tessyn.Web.Tests.Support;

/// <summary>A mail as its reader sees it: headers unfolded, subject and body decoded.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record ReceivedMail(string To, string Subject, string Body, IReadOnlyDictionary<string, string> Headers)
{
	/// <summary>The token of the password link in this mail.</summary>
	public string LinkToken
	{
		get
		{
			const string marker = "/#/set-password/";
			var start = Body.IndexOf(marker, StringComparison.Ordinal);
			if (start < 0)
				throw new InvalidOperationException("No password link in: " + Subject);

			start += marker.Length;
			var end = Body.IndexOfAny([' ', '\r', '\n'], start);
			return Body[start..(end < 0 ? Body.Length : end)];
		}
	}
}
