using PixelWatchPodcastManager.Core.Models;

namespace PixelWatchPodcastManager.Core.Services;

/// <summary>
/// In-memory deletion queue used by the domain tests. Production persistence is
/// handled by <see cref="PodcastDatabase"/>.
/// </summary>
public sealed class DeletionQueue
{
    private readonly Dictionary<string, PendingWatchDeletion> _pending =
        new(StringComparer.OrdinalIgnoreCase);

    private long _nextId;

    public IReadOnlyCollection<PendingWatchDeletion> Pending => _pending.Values.ToArray();

    public PendingWatchDeletion QueuePcDeletion(
        string videoId,
        string localPath,
        string remotePath,
        DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoId);
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);

        var item = new PendingWatchDeletion(
            ++_nextId,
            localPath,
            remotePath,
            Path.GetFileName(localPath),
            now ?? DateTimeOffset.UtcNow);

        _pending[videoId] = item;
        return item;
    }

    public bool ResolveAfterWatchDelete(string videoId) => _pending.Remove(videoId);

    public bool CancelByRestoringPcEpisode(string videoId) => _pending.Remove(videoId);
}
