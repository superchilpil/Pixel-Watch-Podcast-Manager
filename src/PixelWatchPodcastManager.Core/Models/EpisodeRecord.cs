namespace PixelWatchPodcastManager.Core.Models;

public sealed record EpisodeRecord(
    long Id,
    string VideoId,
    string Title,
    string? ChannelName,
    long PlaylistId,
    string PlaylistTitle,
    string WebpageUrl,
    string Status,
    string? LocalFilePath,
    DateTimeOffset? PublishedAt,
    DateTimeOffset DiscoveredAt,
    string? LastError);
