using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using PixelWatchPodcastManager.Core.Models;
using PixelWatchPodcastManager.Core.Services;
namespace PixelWatchPodcastManager.App;
public sealed record LibraryRow(string FileName,string FullPath,double SizeMb,DateTime LastModified);
public sealed record WatchFileRow(string FileName,string RemotePath);
public partial class MainWindow : Window
{
    private readonly PodcastDatabase _db=new();
    private readonly SettingsService _settingsService=new();
    private AppSettings _settings;
    private AdbService _adb;
    private readonly ObservableCollection<LibraryRow> _library=new();
    public MainWindow()
    {
        InitializeComponent();
        _settings=_settingsService.Load();
        _adb=new AdbService(_settings.AdbPath);
        PlaylistGrid.ItemsSource=_db.GetPlaylists(); LibraryGrid.ItemsSource=_library;
        LibraryPathLabel.Text=_settings.LibraryPath; SettingsLibraryPath.Text=_settings.LibraryPath;
        SettingsAdbPath.Text=_settings.AdbPath; SettingsWatchPath.Text=_settings.WatchPath;
        SettingsBitrate.SelectedIndex=_settings.Mp3BitrateKbps switch {128=>0,192=>1,256=>2,_=>3};
        RefreshPending(); RefreshDashboard();
    }
    private void SetPage(string title,int tab){PageTitle.Text=title;Pages.SelectedIndex=tab;}
    private void SetStatus(string text)=>StatusText.Text=text;
    private void RefreshDashboard()=>DashboardSummary.Text=$"Playlists: {_db.GetPlaylists().Count}\nLocal MP3 files: {_library.Count}\nPending watch deletions: {_db.GetPendingDeletions().Count}\n\nThe PC library is the source of truth. Deleting an episode here queues its watch copy for deletion during the next sync.";
    private void RefreshPlaylists()=>PlaylistGrid.ItemsSource=_db.GetPlaylists();
    private void RefreshPending()=>PendingGrid.ItemsSource=_db.GetPendingDeletions();
    private void Dashboard_Click(object s,RoutedEventArgs e)=>SetPage("Dashboard",0);
    private void Playlists_Click(object s,RoutedEventArgs e)=>SetPage("Playlists",1);
    private void Library_Click(object s,RoutedEventArgs e)=>SetPage("Library",2);
    private void Sync_Click(object s,RoutedEventArgs e)=>SetPage("Watch & Sync",3);
    private void Settings_Click(object s,RoutedEventArgs e)=>SetPage("Settings",4);
    private void AddPlaylist_Click(object s,RoutedEventArgs e)
    {
        var url=PlaylistUrl.Text.Trim(); var title=PlaylistTitle.Text.Trim();
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||!(uri.Host.Contains("youtube.com")||uri.Host.Contains("youtu.be"))){MessageBox.Show("Enter a valid YouTube playlist URL.");return;}
        if(string.IsNullOrWhiteSpace(title)) title="YouTube playlist";
        try{_db.AddPlaylist(url,title);RefreshPlaylists();PlaylistUrl.Clear();PlaylistTitle.Clear();SetStatus("Playlist added.");RefreshDashboard();}catch(Exception ex){MessageBox.Show(ex.Message,"Could not add playlist");}
    }
    private void RemovePlaylist_Click(object s,RoutedEventArgs e){if(PlaylistGrid.SelectedItem is not Playlist p)return;if(MessageBox.Show($"Remove playlist '{p.Title}'? Downloaded files will not be deleted.","Confirm",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;_db.RemovePlaylist(p.Id);RefreshPlaylists();RefreshDashboard();}
    private void TogglePlaylist_Click(object s,RoutedEventArgs e){if(PlaylistGrid.SelectedItem is not Playlist p)return;_db.SetPlaylistEnabled(p.Id,!p.Enabled);RefreshPlaylists();}
    private void ScanLibrary_Click(object s,RoutedEventArgs e)
    {
        try{Directory.CreateDirectory(_settings.LibraryPath);_library.Clear();foreach(var f in Directory.EnumerateFiles(_settings.LibraryPath,"*.mp3",SearchOption.AllDirectories)){var i=new FileInfo(f);_library.Add(new(i.Name,f,Math.Round(i.Length/1024d/1024d,2),i.LastWriteTime));}LibraryGrid.Items.Refresh();LibraryPathLabel.Text=_settings.LibraryPath;SetStatus($"Found {_library.Count} MP3 files.");RefreshDashboard();}
        catch(Exception ex){MessageBox.Show(ex.Message,"Library scan failed");}
    }
    private void DeleteEpisode_Click(object s,RoutedEventArgs e)
    {
        var selected=LibraryGrid.SelectedItems.Cast<LibraryRow>().ToList();if(selected.Count==0)return;
        if(MessageBox.Show($"Permanently delete {selected.Count} selected episode(s) from the PC and queue their watch copies for deletion during the next sync?","Confirm deletion",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        foreach(var item in selected)
        {
            try
            {
                var remote=_settings.WatchPath.TrimEnd('/')+"/"+item.FileName;
                File.Delete(item.FullPath);
                _db.QueueDeletion(item.FullPath,remote,item.FileName);
                _library.Remove(item);
            }
            catch(Exception ex){MessageBox.Show($"Could not delete {item.FileName}: {ex.Message}");}
        }
        RefreshPending();RefreshDashboard();SetStatus("Deleted locally and queued watch removals.");
    }
    private async void DiscoverWatch_Click(object s,RoutedEventArgs e)
    {
        try{_adb=new AdbService(SettingsAdbPath.Text.Trim());var result=await _adb.DiscoverAsync();WatchStatus.Text=result;SetStatus("ADB discovery complete.");}catch(Exception ex){WatchStatus.Text=ex.Message;SetStatus("ADB discovery failed.");}
    }
    private async void RefreshWatch_Click(object s,RoutedEventArgs e)
    {
        try
        {
            _adb=new AdbService(SettingsAdbPath.Text.Trim());
            var result=await _adb.ListWatchFilesAsync(SettingsWatchPath.Text.Trim());
            var rows=result.Split(new[]{(char)13,(char)10},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.StartsWith("/")).Select(x=>new WatchFileRow(Path.GetFileName(x),x)).ToList();
            WatchGrid.ItemsSource=rows;
            WatchStatus.Text=$"Found {rows.Count} file(s) on the watch.";
            SetStatus("Watch file listing refreshed.");
        }
        catch(Exception ex){WatchStatus.Text=ex.Message;SetStatus("Watch scan failed.");}
    }
    private async void DeleteWatchFiles_Click(object s,RoutedEventArgs e)
    {
        var selected=WatchGrid.SelectedItems.Cast<WatchFileRow>().ToList();
        if(selected.Count==0)return;
        if(MessageBox.Show($"Permanently remove {selected.Count} selected file(s) from the Pixel Watch?","Confirm watch deletion",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try
        {
            _adb=new AdbService(SettingsAdbPath.Text.Trim());
            foreach(var item in selected) await _adb.DeleteRemoteFileAsync(item.RemotePath);
            await RefreshWatchAfterDelete();
            SetStatus("Selected watch files deleted.");
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"Watch deletion failed");}
    }
    private async Task RefreshWatchAfterDelete()
    {
        var result=await _adb.ListWatchFilesAsync(SettingsWatchPath.Text.Trim());
        var rows=result.Split(new[]{(char)13,(char)10},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.StartsWith("/")).Select(x=>new WatchFileRow(Path.GetFileName(x),x)).ToList();
        WatchGrid.ItemsSource=rows;
        WatchStatus.Text=$"Found {rows.Count} file(s) on the watch.";
    }
    private async void ApplyDeletions_Click(object s,RoutedEventArgs e)
    {
        var pending=_db.GetPendingDeletions();if(pending.Count==0){SetStatus("No pending watch deletions.");return;}
        if(MessageBox.Show($"Remove {pending.Count} queued file(s) from the Pixel Watch? This cannot be undone on the watch.","Confirm watch deletion",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try
        {
            _adb=new AdbService(SettingsAdbPath.Text.Trim());
            foreach(var item in pending)
            {
                // rm -f is intentionally idempotent: an already-missing watch copy is considered resolved.
                await _adb.DeleteRemoteFileAsync(item.RemotePath);
                _db.ResolveDeletion(item.Id);
            }
            RefreshPending();RefreshDashboard();SetStatus("Pending watch deletions processed.");
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"Watch deletion failed");SetStatus("Some watch deletions remain queued.");RefreshPending();}
    }
    private void SaveSettings_Click(object s,RoutedEventArgs e)
    {
        _settings.LibraryPath=SettingsLibraryPath.Text.Trim();_settings.AdbPath=SettingsAdbPath.Text.Trim();_settings.WatchPath=SettingsWatchPath.Text.Trim();
        if(SettingsBitrate.SelectedItem is ComboBoxItem i&&int.TryParse(i.Content.ToString(),out var b))_settings.Mp3BitrateKbps=b;
        _settingsService.Save(_settings);_adb=new AdbService(_settings.AdbPath);LibraryPathLabel.Text=_settings.LibraryPath;SetStatus("Settings saved.");
    }
}
