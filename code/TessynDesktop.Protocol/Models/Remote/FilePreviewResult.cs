using System;

namespace TessynDesktop.Models.Remote;

/// <summary>The handle <c>file.preview</c> issues for a path that occurs in an entry's text.</summary>
/// <param name="Handle">Opaque handle for <c>file.read</c>; valid for a limited time.</param>
/// <param name="Name">File name.</param>
/// <param name="Mime">MIME type from the extension.</param>
/// <param name="Size">File size in bytes.</param>
/// <param name="MtimeUtc">Last write time.</param>
/// <param name="AbsolutePath">The resolved full path of the original file. Filled only for the loopback transport (the local desktop client, which may open the original in the OS default app, FR.26.10); always null on the relay, so the web client never learns a server path.</param>
/// <remarks>Created by Claude</remarks>
public sealed record FilePreviewResult(string Handle, string Name, string Mime, long Size, DateTimeOffset MtimeUtc, string? AbsolutePath = null);
