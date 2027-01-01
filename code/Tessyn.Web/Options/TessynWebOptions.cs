namespace Tessyn.Web.Options;

/// <remarks>Created by Claude</remarks>
public sealed class TessynWebOptions
{
	public AuthOptions Auth { get; set; } = new();
	public LinkOptions Link { get; set; } = new();
	public DeliveryOptions Delivery { get; set; } = new();
	public AttachmentOptions Attachments { get; set; } = new();
	public PushOptions Push { get; set; } = new();
	public RegistrationOptions Registration { get; set; } = new();
	public SmtpOptions Smtp { get; set; } = new();
	public string DataProtectionKeysPath { get; set; } = string.Empty;

	/// <summary>Directory of the state files (accounts, VAPID keys, push subscriptions); empty = the parent of <see cref="DataProtectionKeysPath"/>, and nothing persists when that is empty too.</summary>
	public string StatePath { get; set; } = string.Empty;
}
