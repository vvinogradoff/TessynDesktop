namespace Tessyn.Web.Mail;

/// <summary>One plain-text mail waiting to be sent.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record OutgoingMail(MailKind Kind, string AccountId, string To, string Subject, string Body);
