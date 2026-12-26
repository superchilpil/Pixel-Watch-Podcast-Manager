namespace PixelWatchPodcastManager.Core.Models;

/// <summary>A queued deletion of a local episode's corresponding watch file.</summary>
public sealed record PendingWatchDeletion(
    long Id,
    string LocalPath,
    string RemotePath,
    string FileName,
    DateTimeOffset QueuedAt);
