using Microsoft.Data.Sqlite;
using PixelWatchPodcastManager.Core.Models;
namespace PixelWatchPodcastManager.Core.Services;
public sealed class PodcastDatabase
{
    private readonly string _connectionString;
    public PodcastDatabase()
    {
        var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PixelWatchPodcastManager");
        Directory.CreateDirectory(dir);
        _connectionString=new SqliteConnectionStringBuilder { DataSource=Path.Combine(dir,"podcasts.db") }.ToString();
        using var c=new SqliteConnection(_connectionString); c.Open(); using var cmd=c.CreateCommand();
        cmd.CommandText="""
        CREATE TABLE IF NOT EXISTS Playlists(Id INTEGER PRIMARY KEY AUTOINCREMENT, Url TEXT NOT NULL UNIQUE, Title TEXT NOT NULL, Enabled INTEGER NOT NULL DEFAULT 1, LastChecked TEXT NULL);
        CREATE TABLE IF NOT EXISTS PendingWatchDeletions(Id INTEGER PRIMARY KEY AUTOINCREMENT, LocalPath TEXT NOT NULL, RemotePath TEXT NOT NULL, FileName TEXT NOT NULL, QueuedAt TEXT NOT NULL, UNIQUE(RemotePath));
        """;
        cmd.ExecuteNonQuery();
    }
    public List<Playlist> GetPlaylists()
    {
        using var c=new SqliteConnection(_connectionString); c.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="SELECT Id,Url,Title,Enabled,LastChecked FROM Playlists ORDER BY Title";
        using var r=cmd.ExecuteReader(); var list=new List<Playlist>();
        while(r.Read()) list.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetInt64(3)==1,r.IsDBNull(4)?null:DateTimeOffset.Parse(r.GetString(4))));
        return list;
    }
    public void AddPlaylist(string url,string title)
    {
        using var c=new SqliteConnection(_connectionString); c.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="INSERT INTO Playlists(Url,Title) VALUES($url,$title)"; cmd.Parameters.AddWithValue("$url",url); cmd.Parameters.AddWithValue("$title",title); cmd.ExecuteNonQuery();
    }
    public void RemovePlaylist(long id)
    {
        using var c=new SqliteConnection(_connectionString); c.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="DELETE FROM Playlists WHERE Id=$id"; cmd.Parameters.AddWithValue("$id",id); cmd.ExecuteNonQuery();
    }
    public void SetPlaylistEnabled(long id,bool enabled)
    {
        using var c=new SqliteConnection(_connectionString); c.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="UPDATE Playlists SET Enabled=$enabled WHERE Id=$id"; cmd.Parameters.AddWithValue("$enabled",enabled?1:0); cmd.Parameters.AddWithValue("$id",id); cmd.ExecuteNonQuery();
    }
    public void QueueDeletion(string localPath,string remotePath,string fileName)
    {
        using var c=new SqliteConnection(_connectionString); c.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="INSERT OR IGNORE INTO PendingWatchDeletions(LocalPath,RemotePath,FileName,QueuedAt) VALUES($local,$remote,$name,$date)";
        cmd.Parameters.AddWithValue("$local",localPath); cmd.Parameters.AddWithValue("$remote",remotePath); cmd.Parameters.AddWithValue("$name",fileName); cmd.Parameters.AddWithValue("$date",DateTimeOffset.UtcNow.ToString("O")); cmd.ExecuteNonQuery();
    }
    public List<PendingWatchDeletion> GetPendingDeletions()
    {
        using var c=new SqliteConnection(_connectionString); c.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="SELECT Id,LocalPath,RemotePath,FileName,QueuedAt FROM PendingWatchDeletions ORDER BY QueuedAt";
        using var r=cmd.ExecuteReader(); var list=new List<PendingWatchDeletion>(); while(r.Read()) list.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),DateTimeOffset.Parse(r.GetString(4)))); return list;
    }
    public void ResolveDeletion(long id)
    {
        using var c=new SqliteConnection(_connectionString); c.Open(); using var cmd=c.CreateCommand(); cmd.CommandText="DELETE FROM PendingWatchDeletions WHERE Id=$id"; cmd.Parameters.AddWithValue("$id",id); cmd.ExecuteNonQuery();
    }
}
