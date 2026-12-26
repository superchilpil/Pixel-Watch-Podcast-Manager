namespace PixelWatchPodcastManager.Core.Models;
public sealed record Playlist(long Id, string Url, string Title, bool Enabled, DateTimeOffset? LastChecked);
