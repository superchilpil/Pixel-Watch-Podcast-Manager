using Microsoft.Data.Sqlite;
using PixelWatchPodcastManager.Core.Models;

namespace PixelWatchPodcastManager.Core.Services;

public sealed class PodcastDatabase
{
    private readonly string _connectionString;

    public PodcastDatabase()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PixelWatchPodcastManager");
        Directory.CreateDirectory(dir);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dir, "podcasts.db")
        }.ToString();

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Playlists(
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Url TEXT NOT NULL UNIQUE,
                Title TEXT NOT NULL,
                Enabled INTEGER NOT NULL DEFAULT 1,
                LastChecked TEXT NULL);

            CREATE TABLE IF NOT EXISTS Episodes(
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                VideoId TEXT NOT NULL UNIQUE,
                Title TEXT NOT NULL,
                PlaylistId INTEGER NOT NULL,
                WebpageUrl TEXT NOT NULL,
                Status TEXT NOT NULL DEFAULT 'Discovered',
                LocalFilePath TEXT NULL,
                PublishedAt TEXT NULL,
                DiscoveredAt TEXT NOT NULL,
                LastError TEXT NULL,
                ChannelName TEXT NULL);

            CREATE INDEX IF NOT EXISTS IX_Episodes_Status ON Episodes(Status);

            CREATE TABLE IF NOT EXISTS PlaylistEpisodes(
                PlaylistId INTEGER NOT NULL,
                VideoId TEXT NOT NULL,
                PRIMARY KEY(PlaylistId, VideoId));

            CREATE TABLE IF NOT EXISTS PendingWatchDeletions(
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                LocalPath TEXT NOT NULL,
                RemotePath TEXT NOT NULL,
                FileName TEXT NOT NULL,
                QueuedAt TEXT NOT NULL,
                UNIQUE(RemotePath));
            """;
        command.ExecuteNonQuery();
        try
        {
            using var migration = connection.CreateCommand();
            migration.CommandText = "ALTER TABLE Episodes ADD COLUMN ChannelName TEXT NULL";
            migration.ExecuteNonQuery();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 && ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase)) { }

        using (var backfill = connection.CreateCommand())
        {
            backfill.CommandText = "INSERT OR IGNORE INTO PlaylistEpisodes(PlaylistId, VideoId) SELECT PlaylistId, VideoId FROM Episodes";
            backfill.ExecuteNonQuery();
        }
    }

    public List<Playlist> GetPlaylists()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Url, Title, Enabled, LastChecked FROM Playlists ORDER BY Title";
        using var reader = command.ExecuteReader();

        var playlists = new List<Playlist>();
        while (reader.Read())
        {
            playlists.Add(new Playlist(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt64(3) == 1,
                reader.IsDBNull(4) ? null : DateTimeOffset.Parse(reader.GetString(4))));
        }

        return playlists;
    }

    public void UpdatePlaylistTitle(long id, string title)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Playlists SET Title = $title WHERE Id = $id";
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void AddPlaylist(string url, string title)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Playlists(Url, Title) VALUES($url, $title)";
        command.Parameters.AddWithValue("$url", url);
        command.Parameters.AddWithValue("$title", title);
        command.ExecuteNonQuery();
    }

    public void RemovePlaylist(long id)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        using (var mapping = connection.CreateCommand())
        {
            mapping.CommandText = "DELETE FROM PlaylistEpisodes WHERE PlaylistId = $id";
            mapping.Parameters.AddWithValue("$id", id);
            mapping.ExecuteNonQuery();
        }
        command.CommandText = "DELETE FROM Playlists WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void SetPlaylistEnabled(long id, bool enabled)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Playlists SET Enabled = $enabled WHERE Id = $id";
        command.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void QueueDeletion(string localPath, string remotePath, string fileName)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO PendingWatchDeletions(LocalPath, RemotePath, FileName, QueuedAt)
            VALUES($local, $remote, $name, $date)
            """;
        command.Parameters.AddWithValue("$local", localPath);
        command.Parameters.AddWithValue("$remote", remotePath);
        command.Parameters.AddWithValue("$name", fileName);
        command.Parameters.AddWithValue("$date", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    public List<PendingWatchDeletion> GetPendingDeletions()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, LocalPath, RemotePath, FileName, QueuedAt
            FROM PendingWatchDeletions
            ORDER BY QueuedAt
            """;
        using var reader = command.ExecuteReader();

        var pending = new List<PendingWatchDeletion>();
        while (reader.Read())
        {
            pending.Add(new PendingWatchDeletion(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                DateTimeOffset.Parse(reader.GetString(4))));
        }

        return pending;
    }

    public void ResolveDeletion(long id)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM PendingWatchDeletions WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public int AddDiscoveredEpisodes(long playlistId, IEnumerable<DiscoveredVideo> videos)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var added = 0;
        foreach (var video in videos)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR IGNORE INTO Episodes(VideoId, Title, ChannelName, PlaylistId, WebpageUrl, Status, PublishedAt, DiscoveredAt)
                VALUES($id, $title, $channel, $playlist, $url, 'Discovered', $published, $discovered)
                """;
            command.Parameters.AddWithValue("$id", video.VideoId);
            command.Parameters.AddWithValue("$title", video.Title);
            command.Parameters.AddWithValue("$channel", video.ChannelName ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("$playlist", playlistId);
            command.Parameters.AddWithValue("$url", video.WebpageUrl);
            command.Parameters.AddWithValue("$published", video.PublishedAt?.ToString("O") ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("$discovered", DateTimeOffset.UtcNow.ToString("O"));
            added += command.ExecuteNonQuery();
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE Episodes SET ChannelName = COALESCE(ChannelName, $channel) WHERE VideoId = $id";
            update.Parameters.AddWithValue("$channel", video.ChannelName ?? (object)DBNull.Value);
            update.Parameters.AddWithValue("$id", video.VideoId);
            update.ExecuteNonQuery();
            using var mapping = connection.CreateCommand();
            mapping.Transaction = transaction;
            mapping.CommandText = "INSERT OR IGNORE INTO PlaylistEpisodes(PlaylistId, VideoId) VALUES($playlist, $id)";
            mapping.Parameters.AddWithValue("$playlist", playlistId);
            mapping.Parameters.AddWithValue("$id", video.VideoId);
            mapping.ExecuteNonQuery();
        }
        transaction.Commit();
        return added;
    }


    public List<EpisodeRecord> RemoveMissingPlaylistEpisodes(long playlistId, IEnumerable<string> currentVideoIds)
    {
        var currentIds = currentVideoIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var removedFromPlaylist = new List<EpisodeRecord>();
        using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = """
                SELECT e.Id, e.VideoId, e.Title, e.ChannelName, e.PlaylistId, p.Title,
                       e.WebpageUrl, e.Status, e.LocalFilePath, e.PublishedAt, e.DiscoveredAt, e.LastError
                FROM PlaylistEpisodes pe
                JOIN Episodes e ON e.VideoId = pe.VideoId
                LEFT JOIN Playlists p ON p.Id = e.PlaylistId
                WHERE pe.PlaylistId = $playlist
                """;
            select.Parameters.AddWithValue("$playlist", playlistId);
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                var videoId = reader.GetString(1);
                if (currentIds.Contains(videoId)) continue;
                removedFromPlaylist.Add(new EpisodeRecord(
                    reader.GetInt64(0), videoId, reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.GetInt64(4), reader.IsDBNull(5) ? "Removed playlist" : reader.GetString(5),
                    reader.GetString(6), reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.IsDBNull(9) ? null : DateTimeOffset.Parse(reader.GetString(9)),
                    DateTimeOffset.Parse(reader.GetString(10)),
                    reader.IsDBNull(11) ? null : reader.GetString(11)));
            }
        }

        var orphaned = new List<EpisodeRecord>();
        foreach (var episode in removedFromPlaylist)
        {
            using (var removeMapping = connection.CreateCommand())
            {
                removeMapping.Transaction = transaction;
                removeMapping.CommandText = "DELETE FROM PlaylistEpisodes WHERE PlaylistId = $playlist AND VideoId = $video";
                removeMapping.Parameters.AddWithValue("$playlist", playlistId);
                removeMapping.Parameters.AddWithValue("$video", episode.VideoId);
                removeMapping.ExecuteNonQuery();
            }

            using var membership = connection.CreateCommand();
            membership.Transaction = transaction;
            membership.CommandText = "SELECT EXISTS(SELECT 1 FROM PlaylistEpisodes WHERE VideoId = $video)";
            membership.Parameters.AddWithValue("$video", episode.VideoId);
            if (Convert.ToInt64(membership.ExecuteScalar()) != 0) continue;

            using var deleteEpisode = connection.CreateCommand();
            deleteEpisode.Transaction = transaction;
            deleteEpisode.CommandText = "DELETE FROM Episodes WHERE Id = $id";
            deleteEpisode.Parameters.AddWithValue("$id", episode.Id);
            deleteEpisode.ExecuteNonQuery();
            orphaned.Add(episode);
        }

        transaction.Commit();
        return orphaned;
    }

    public List<EpisodeRecord> GetEpisodes(bool includeDownloaded = true, long? playlistId = null)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT e.Id, e.VideoId, e.Title, e.ChannelName, COALESCE($playlistId, e.PlaylistId),
                   COALESCE(selected.Title, original.Title, 'Removed playlist'),
                   e.WebpageUrl, e.Status, e.LocalFilePath, e.PublishedAt, e.DiscoveredAt, e.LastError
            FROM Episodes e
            LEFT JOIN Playlists original ON original.Id = e.PlaylistId
            LEFT JOIN PlaylistEpisodes pe ON pe.VideoId = e.VideoId AND pe.PlaylistId = $playlistId
            LEFT JOIN Playlists selected ON selected.Id = pe.PlaylistId
            WHERE ($includeDownloaded = 1 OR e.Status NOT IN ('Downloaded', 'Deleted'))
              AND ($playlistId IS NULL OR pe.PlaylistId IS NOT NULL)
            ORDER BY e.DiscoveredAt DESC
            """;
        command.Parameters.AddWithValue("$includeDownloaded", includeDownloaded ? 1 : 0);
        command.Parameters.AddWithValue("$playlistId", playlistId is null ? DBNull.Value : playlistId.Value);
        using var reader = command.ExecuteReader();
        var result = new List<EpisodeRecord>();
        while (reader.Read())
        {
            result.Add(new EpisodeRecord(
                reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetInt64(4), reader.GetString(5), reader.GetString(6),
                reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : DateTimeOffset.Parse(reader.GetString(9)),
                DateTimeOffset.Parse(reader.GetString(10)),
                reader.IsDBNull(11) ? null : reader.GetString(11)));
        }
        return result;
    }

    public void SetEpisodeStatus(long id, string status, string? localFilePath = null, string? error = null)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Episodes SET Status = $status,
                LocalFilePath = COALESCE($path, LocalFilePath),
                LastError = $error
            WHERE Id = $id
            """;
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$path", localFilePath is null ? DBNull.Value : localFilePath);
        command.Parameters.AddWithValue("$error", error is null ? DBNull.Value : error);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void SetEpisodeStatusByLocalPath(string localFilePath, string status, string? error = null)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Episodes SET Status = $status, LastError = $error
            WHERE LocalFilePath = $path
            """;
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$error", error is null ? DBNull.Value : error);
        command.Parameters.AddWithValue("$path", localFilePath);
        command.ExecuteNonQuery();
    }

    public void DeleteEpisode(long episodeId)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        using (var mapping = connection.CreateCommand())
        {
            mapping.CommandText = "DELETE FROM PlaylistEpisodes WHERE VideoId = (SELECT VideoId FROM Episodes WHERE Id = $id)";
            mapping.Parameters.AddWithValue("$id", episodeId);
            mapping.ExecuteNonQuery();
        }
        command.CommandText = "DELETE FROM Episodes WHERE Id = $id";
        command.Parameters.AddWithValue("$id", episodeId);
        command.ExecuteNonQuery();
    }

    public void UpdatePlaylistChecked(long playlistId)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Playlists SET LastChecked = $checked WHERE Id = $id";
        command.Parameters.AddWithValue("$checked", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", playlistId);
        command.ExecuteNonQuery();
    }

}
