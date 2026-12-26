namespace PixelWatchPodcastManager.Core.Models;
public sealed record PodcastEpisode(string VideoId, string Title, string PlaylistId, string? LocalFilePath, DateTimeOffset? PublishedAt, EpisodeStatus Status);
public enum EpisodeStatus { Discovered, Queued, Downloading, Downloaded, Failed, Deleted }
