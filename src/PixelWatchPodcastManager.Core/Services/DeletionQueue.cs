using PixelWatchPodcastManager.Core.Models;
namespace PixelWatchPodcastManager.Core.Services;
/// <summary>Domain behavior for the deletion queue. Durable persistence is added in a later milestone.</summary>
public sealed class DeletionQueue
{
    private readonly Dictionary<string, PendingWatchDeletion> _pending = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyCollection<PendingWatchDeletion> Pending => _pending.Values.ToArray();
    public PendingWatchDeletion QueuePcDeletion(string videoId, string remotePath, DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoId);
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);
        var item = new PendingWatchDeletion(videoId, remotePath, now ?? DateTimeOffset.UtcNow);
        _pending[videoId] = item;
        return item;
    }
    public bool ResolveAfterWatchDelete(string videoId) => _pending.Remove(videoId);
    public bool CancelByRestoringPcEpisode(string videoId) => _pending.Remove(videoId);
}
