using PixelWatchPodcastManager.Core.Services;
using Xunit;

namespace PixelWatchPodcastManager.Core.Tests;

public sealed class DeletionQueueTests
{
    [Fact]
    public void PcDeletionAlwaysQueuesWatchCopy()
    {
        var queue = new DeletionQueue();
        var item = queue.QueuePcDeletion(
            "youtube-123",
            @"C:\Podcasts\episode.mp3",
            "/sdcard/Music/Podcasts/episode.mp3");

        Assert.Single(queue.Pending);
        Assert.Equal(@"C:\Podcasts\episode.mp3", item.LocalPath);
        Assert.Equal("/sdcard/Music/Podcasts/episode.mp3", item.RemotePath);
        Assert.Equal("episode.mp3", item.FileName);
    }

    [Fact]
    public void SuccessfulWatchDeletionResolvesQueueEntry()
    {
        var queue = new DeletionQueue();
        queue.QueuePcDeletion("youtube-123", @"C:\Podcasts\episode.mp3", "/watch/episode.mp3");

        Assert.True(queue.ResolveAfterWatchDelete("youtube-123"));
        Assert.Empty(queue.Pending);
    }

    [Fact]
    public void RestoringPcEpisodeCancelsPendingWatchDeletion()
    {
        var queue = new DeletionQueue();
        queue.QueuePcDeletion("youtube-123", @"C:\Podcasts\episode.mp3", "/watch/episode.mp3");

        Assert.True(queue.CancelByRestoringPcEpisode("youtube-123"));
        Assert.Empty(queue.Pending);
    }

    [Fact]
    public void DuplicateQueueRequestReplacesEntryWithoutDuplicatingIt()
    {
        var queue = new DeletionQueue();
        queue.QueuePcDeletion("youtube-123", @"C:\Podcasts\old.mp3", "/watch/old.mp3");
        queue.QueuePcDeletion("youtube-123", @"C:\Podcasts\new.mp3", "/watch/new.mp3");

        var item = Assert.Single(queue.Pending);
        Assert.Equal("/watch/new.mp3", item.RemotePath);
        Assert.Equal("new.mp3", item.FileName);
    }
    [Fact]
    public void SettingsDefaultTo320KbpsAndWatchDestination()
    {
        var settings = new AppSettings();

        Assert.Equal(320, settings.Mp3BitrateKbps);
        Assert.Equal("/sdcard/Music/Podcasts/", settings.WatchPath);
        Assert.False(string.IsNullOrWhiteSpace(settings.LibraryPath));
        Assert.False(string.IsNullOrWhiteSpace(settings.AdbPath));
    }
}
