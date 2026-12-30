namespace Tessyn.Web.Link;

/// <summary>Whose blob it is and how many bytes of it count against that account's quota.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class BlobOwnership
{
	public BlobOwnership(string accountId)
	{
		AccountId = accountId;
	}

	public string AccountId { get; }

	/// <summary>Grows while the upload arrives; only changed under the blob store's lock.</summary>
	public long Bytes { get; set; }
}
