namespace PixelWatchPodcastManager.Core.Models;
/// <summary>A durable request to remove a PC-deleted episode from the watch on its next sync.</summary>
public sealed record PendingWatchDeletion(string VideoId, string RemotePath, DateTimeOffset QueuedAt, string Reason = "Deleted from PC library");
