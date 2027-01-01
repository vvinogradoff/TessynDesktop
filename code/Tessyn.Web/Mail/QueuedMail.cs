namespace Tessyn.Web.Mail;

/// <summary>A mail in the queue and how often sending it has failed.</summary>
/// <remarks>Created by Claude</remarks>
public sealed record QueuedMail(OutgoingMail Mail, int FailedAttempts);
