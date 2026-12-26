using Xunit;
using PixelWatchPodcastManager.Core.Services;
namespace PixelWatchPodcastManager.Core.Tests;
public sealed class DeletionQueueTests
{
    [Fact] public void PcDeletionAlwaysQueuesWatchCopy() { var q=new DeletionQueue(); var item=q.QueuePcDeletion("youtube-123","/sdcard/Music/Podcasts/episode.mp3"); Assert.Single(q.Pending); Assert.Equal("youtube-123",item.VideoId); }
    [Fact] public void SuccessfulWatchDeletionResolvesQueueEntry() { var q=new DeletionQueue(); q.QueuePcDeletion("youtube-123","/watch/episode.mp3"); Assert.True(q.ResolveAfterWatchDelete("youtube-123")); Assert.Empty(q.Pending); }
    [Fact] public void RestoringPcEpisodeCancelsPendingWatchDeletion() { var q=new DeletionQueue(); q.QueuePcDeletion("youtube-123","/watch/episode.mp3"); Assert.True(q.CancelByRestoringPcEpisode("youtube-123")); Assert.Empty(q.Pending); }
    [Fact] public void DuplicateQueueRequestDoesNotDuplicateEntry() { var q=new DeletionQueue(); q.QueuePcDeletion("youtube-123","/watch/old.mp3"); q.QueuePcDeletion("youtube-123","/watch/new.mp3"); Assert.Single(q.Pending); Assert.Equal("/watch/new.mp3",q.Pending.Single().RemotePath); }
}
