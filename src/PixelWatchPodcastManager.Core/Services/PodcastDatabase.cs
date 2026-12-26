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

            CREATE TABLE IF NOT EXISTS PendingWatchDeletions(
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                LocalPath TEXT NOT NULL,
                RemotePath TEXT NOT NULL,
                FileName TEXT NOT NULL,
                QueuedAt TEXT NOT NULL,
                UNIQUE(RemotePath));
            """;
        command.ExecuteNonQuery();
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
}
