using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Net.Http;
using System.Diagnostics;
using System.Text.Json;
using Forms = System.Windows.Forms;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using PixelWatchPodcastManager.Core.Models;
using PixelWatchPodcastManager.Core.Services;

namespace PixelWatchPodcastManager.App;

public sealed record LibraryRow(string FileName, string FullPath, double SizeMb, DateTime LastModified);
public sealed record WatchFileRow(string FileName, string RemotePath);

public partial class MainWindow : Window
{
    private readonly PodcastDatabase _db = new();
    private readonly SettingsService _settingsService = new();
    private AppSettings _settings;
    private AdbService _adb;
    private YtDlpService _ytDlp;
    private readonly ObservableCollection<LibraryRow> _library = new();
    private bool _busy;
    private readonly DispatcherTimer _playlistTimer = new();
    private readonly DispatcherTimer _watchMonitorTimer = new();
    private bool? _watchWasConnected;
    private bool _watchUpdatePending;
    private bool _automaticWatchUpdateRunning;
    private Forms.NotifyIcon? _trayIcon;
    private bool _allowExit;
    private static readonly HttpClient UpdateHttp = CreateUpdateHttpClient();
    private const string ReleasesApi = "https://api.github.com/repos/superchilpil/Pixel-Watch-Podcast-Manager/releases/latest";
    private string? _availableUpdateVersion;
    private string? _availableUpdateUrl;
    private string? _availableUpdateAssetName;

    private static HttpClient CreateUpdateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Pixel-Watch-Podcast-Manager-Updater");
        return client;
    }

    private static Version CurrentVersion =>
        typeof(MainWindow).Assembly.GetName().Version ?? new Version(0, 0);

    public MainWindow()
    {
        InitializeComponent();
        Pages.SelectedIndex = 0;
        PageTitle.Text = "Dashboard";
        _settings = _settingsService.Load();
        Directory.CreateDirectory(_settings.LibraryPath);
        _settingsService.Save(_settings);
        _adb = new AdbService(_settings.AdbPath);
        _ytDlp = CreateYtDlpService();

        PlaylistGrid.ItemsSource = _db.GetPlaylists();
        EpisodeGrid.ItemsSource = _db.GetEpisodes();
        LibraryGrid.ItemsSource = _library;

        LibraryPathLabel.Text = _settings.LibraryPath;
        SettingsLibraryPath.Text = _settings.LibraryPath;
        SettingsAdbPath.Text = _settings.AdbPath;
        SettingsYtDlpPath.Text = _settings.PythonPath;
        SettingsFfmpegPath.Text = _settings.FfmpegPath;
        SettingsAutoCheck.IsChecked = _settings.AutoCheckEnabled;
        AutoWatchUpdatesToggle.IsChecked = _settings.AutoWatchUpdatesEnabled;
        RefreshAutomaticWatchUpdateStatus();
        SettingsCheckIntervalHours.Text = _settings.CheckIntervalHours.ToString();
        SettingsWatchPath.Text = _settings.WatchPath;
        SettingsBitrate.SelectedIndex = _settings.Mp3BitrateKbps switch { 128 => 0, 192 => 1, 256 => 2, _ => 3 };
        AutoWatchUpdatesToggle.Checked += AutoWatchUpdatesToggle_Changed;
        AutoWatchUpdatesToggle.Unchecked += AutoWatchUpdatesToggle_Changed;

        RefreshPending();
        RefreshDashboard();
        ConfigureTrayIcon();
    }


    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Pages.SelectedIndex = 0;
        PageTitle.Text = "Dashboard";
        // Reconcile files removed outside the app before any startup/reconnect download pass.
        ScanLibrary_Click(this, new RoutedEventArgs());
        ConfigurePlaylistTimer();
        ConfigureWatchMonitor();
        var bootstrapper = new ToolBootstrapper();
        var missing = new List<string>();
        if (!File.Exists(_settings.AdbPath) && !bootstrapper.IsAdbInstalled) missing.Add("Android Platform Tools (ADB)");
        if (!bootstrapper.IsYtDlpInstalled) missing.Add("yt-dlp and YouTube PO-token providers");
        var ffmpegConfigured = File.Exists(_settings.FfmpegPath)
            || (Directory.Exists(_settings.FfmpegPath) && File.Exists(Path.Combine(_settings.FfmpegPath, "ffmpeg.exe")));
        if (!ffmpegConfigured && !bootstrapper.IsFfmpegInstalled) missing.Add("FFmpeg");

        if (missing.Count == 0)
        {
            await RefreshDashboardWatchStatusAsync();
            return;
        }

        var message = "The following required tools are missing:\n\n"
            + string.Join("\n", missing.Select(name => "• " + name))
            + "\n\nDownload and install them automatically now?\n\n"
            + "Files will be stored in your per-user application Tools folder. An internet connection is required.";
        if (MessageBox.Show(message, "Set up required tools", MessageBoxButton.YesNo, MessageBoxImage.Question)
            != MessageBoxResult.Yes)
        {
            SetStatus("Tool setup skipped. Configure the executable paths in Settings when ready.");
            await RefreshDashboardWatchStatusAsync();
            return;
        }

        try
        {
            SetStatus("Preparing required tools...");
            var progress = new Progress<string>(line => SetStatus(line));
            var installed = await bootstrapper.InstallMissingAsync(progress);
            _settings.AdbPath = installed.AdbPath;
            _settings.PythonPath = installed.PythonPath;
            _settings.YtDlpPath = ToolPaths.DefaultYtDlpPath;
            _settings.NodePath = installed.NodePath;
            _settings.BgutilServerPath = installed.BgutilServerPath;
            _settings.FfmpegPath = installed.FfmpegPath;
            _settingsService.Save(_settings);
            SettingsAdbPath.Text = _settings.AdbPath;
            SettingsYtDlpPath.Text = _settings.PythonPath;
            SettingsFfmpegPath.Text = _settings.FfmpegPath;
            _adb = new AdbService(_settings.AdbPath);
            _ytDlp = CreateYtDlpService();
            SetStatus("ADB, yt-dlp and FFmpeg are installed and ready.");
            MessageBox.Show("All required tools were installed successfully.", "Setup complete",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await RefreshDashboardWatchStatusAsync();
        }
        catch (Exception ex)
        {
            SetStatus("Tool installation failed.");
            MessageBox.Show("The tools could not be installed. Check your internet connection and try again.\n\n" + ex.Message,
                "Tool setup failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private YtDlpService CreateYtDlpService() =>
        new(_settings.PythonPath, _settings.FfmpegPath, _settings.NodePath, _settings.BgutilServerPath);

    private void SetPage(string title, int tab) { PageTitle.Text = title; Pages.SelectedIndex = tab; }

    private void RefreshAutomaticWatchUpdateStatus()
    {
        var lastRun = _settings.LastAutomaticWatchUpdate is { } timestamp
            ? timestamp.ToLocalTime().ToString("g")
            : "Never";
        AutomaticWatchUpdateStatus.Text = $"Last automatic update: {lastRun} — {_settings.LastAutomaticWatchUpdateResult}";
    }

    private void ConfigureWatchMonitor()
    {
        _watchMonitorTimer.Stop();
        _watchMonitorTimer.Tick -= WatchMonitorTimer_Tick;
        if (!_settings.AutoWatchUpdatesEnabled) return;
        // Poll frequently enough to catch a disconnect/reconnect between hourly playlist checks.
        _watchMonitorTimer.Interval = TimeSpan.FromHours(1);
        _watchMonitorTimer.Tick += WatchMonitorTimer_Tick;
        _watchMonitorTimer.Start();
    }

    private async void AutoWatchUpdatesToggle_Changed(object sender, RoutedEventArgs e)
    {
        _settings.AutoWatchUpdatesEnabled = AutoWatchUpdatesToggle.IsChecked == true;
        _settingsService.Save(_settings);
        ConfigureWatchMonitor();
        SetStatus(_settings.AutoWatchUpdatesEnabled
            ? "Automatic watch updates enabled. Checking the current ADB connection..."
            : "Automatic watch updates disabled.");
        if (_settings.AutoWatchUpdatesEnabled)
            await PollWatchConnectionAsync();
    }

    private async void WatchMonitorTimer_Tick(object? sender, EventArgs e) =>
        await PollWatchConnectionAsync();

    private async Task PollWatchConnectionAsync()
    {
        if (!_settings.AutoWatchUpdatesEnabled || _automaticWatchUpdateRunning) return;
        try
        {
            _adb = new AdbService(_settings.AdbPath);
            var watch = await _adb.GetConnectedWatchInfoAsync();
            var connected = watch is not null;
            if (connected && _watchWasConnected != true)
                _watchUpdatePending = true;
            _watchWasConnected = connected;

            if (connected)
            {
                var manufacturer = watch!.Manufacturer?.Trim();
                var model = watch.Model?.Replace('_', ' ').Trim();
                var watchName = string.Join(" ", new[] { manufacturer, model }
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.OrdinalIgnoreCase));
                DashboardWatchStatus.Text = $"Watch status: Connected — {watchName}";
                DashboardWatchStatus.Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(34, 197, 94));
                if (_watchUpdatePending && !_busy)
                    await RunAutomaticWatchUpdateAsync();
            }
            else
            {
                DashboardWatchStatus.Text = "Watch status: Disconnected";
                DashboardWatchStatus.Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(239, 68, 68));
            }
        }
        catch (Exception ex)
        {
            DashboardWatchStatus.Text = $"Watch status: Unavailable — {ex.Message}";
        }
    }

    private async Task RunAutomaticWatchUpdateAsync()
    {
        if (_automaticWatchUpdateRunning || _busy || !_settings.AutoWatchUpdatesEnabled) return;
        _automaticWatchUpdateRunning = true;
        _watchUpdatePending = false;
        var result = "Completed";
        try
        {
            SetStatus("Automatic watch update: checking the local library...");
            ReconcileMissingLibraryFiles();
            ScanLibrary_Click(this, new RoutedEventArgs());
            SetStatus("Automatic watch update: checking enabled playlists...");
            await CheckEnabledPlaylistsAsync(allEnabled: true, silent: true);
            if (!_settings.AutoWatchUpdatesEnabled) return;

            var pendingDownloads = _db.GetEpisodes(includeDownloaded: false);
            if (pendingDownloads.Count > 0)
            {
                SetStatus($"Automatic watch update: downloading {pendingDownloads.Count} new episode(s)...");
                await DownloadEpisodesAsync(pendingDownloads);
            }
            if (!_settings.AutoWatchUpdatesEnabled) return;

            SetStatus("Automatic watch update: transferring missing files to the watch...");
            await PushLibraryAsync(confirm: false, silent: true);
            var syncSummary = StatusText.Text;
            result = syncSummary.Contains("failed", StringComparison.OrdinalIgnoreCase)
                ? syncSummary : "Finished; " + syncSummary;
            SetStatus("Automatic watch update finished. " + syncSummary);
            var notification = syncSummary.Length > 180 ? syncSummary[..180] : syncSummary;
            _trayIcon?.ShowBalloonTip(5000, "Pixel Watch Podcast Manager",
                "Automatic watch update finished. " + notification,
                syncSummary.Contains("failed", StringComparison.OrdinalIgnoreCase)
                    ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            result = "Failed: " + ex.Message;
            SetStatus("Automatic watch update failed: " + ex.Message);
            _trayIcon?.ShowBalloonTip(7000, "Automatic watch update failed",
                ex.Message.Length > 180 ? ex.Message[..180] : ex.Message,
                Forms.ToolTipIcon.Error);
        }
        finally
        {
            _settings.LastAutomaticWatchUpdate = DateTimeOffset.UtcNow;
            _settings.LastAutomaticWatchUpdateResult = result;
            _settingsService.Save(_settings);
            RefreshAutomaticWatchUpdateStatus();
            RefreshDashboard();
            _automaticWatchUpdateRunning = false;
        }
    }
    private void SetStatus(string text) => StatusText.Text = text;
    private void RefreshDashboard() => DashboardSummary.Text =
        $"Playlists: {_db.GetPlaylists().Count}\nLocal MP3 files: {_library.Count}\nDiscovered / queued episodes: {_db.GetEpisodes(false).Count}\nPending watch deletions: {_db.GetPendingDeletions().Count}";
    private void RefreshPlaylists()
    {
        var selectedId = (PlaylistGrid.SelectedItem as Playlist)?.Id;
        PlaylistGrid.ItemsSource = _db.GetPlaylists();
        if (selectedId is not null)
            PlaylistGrid.SelectedItem = ((IEnumerable<Playlist>)PlaylistGrid.ItemsSource)
                .FirstOrDefault(playlist => playlist.Id == selectedId.Value);
    }
    private void RefreshEpisodes()
    {
        var selectedPlaylist = PlaylistGrid.SelectedItem as Playlist;
        EpisodeGrid.ItemsSource = _db.GetEpisodes(playlistId: selectedPlaylist?.Id);
    }

    private void PlaylistGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshEpisodes();

    private async void DashboardCheck_Click(object sender, RoutedEventArgs e) =>
        await CheckEnabledPlaylistsAsync(allEnabled: true);

    private async void DashboardDownload_Click(object sender, RoutedEventArgs e) =>
        await DownloadEpisodesAsync(_db.GetEpisodes(includeDownloaded: false));

    private async void RefreshDashboardWatch_Click(object sender, RoutedEventArgs e) =>
        await RefreshDashboardWatchStatusAsync();

    private async Task RefreshDashboardWatchStatusAsync()
    {
        try
        {
            _adb = new AdbService(_settings.AdbPath);
            var watch = await _adb.GetConnectedWatchInfoAsync();
            if (watch is null)
            {
                DashboardWatchStatus.Text = "Watch status: Disconnected";
                DashboardWatchStatus.Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(239, 68, 68));
            }
            else
            {
                var manufacturer = watch.Manufacturer?.Trim();
                var model = watch.Model?.Replace('_', ' ').Trim();
                var watchName = string.Join(" ", new[] { manufacturer, model }
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.OrdinalIgnoreCase));
                DashboardWatchStatus.Text = $"Watch status: Connected — {watchName}";
                DashboardWatchStatus.Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(34, 197, 94));
            }
        }
        catch (Exception ex)
        {
            DashboardWatchStatus.Text = $"Watch status: Unavailable — {ex.Message}";
            DashboardWatchStatus.Foreground = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(239, 68, 68));
        }
        await PollWatchConnectionAsync();
    }
    private void RefreshPending() => PendingGrid.ItemsSource = _db.GetPendingDeletions();


    private void ConfigureTrayIcon()
    {
        if (_trayIcon is not null) return;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Pixel Watch Podcast Manager", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Check playlists for updates", null, async (_, _) => await CheckEnabledPlaylistsAsync(allEnabled: true));
        menu.Items.Add("Push missing files to connected watch", null, async (_, _) => await PushLibraryFromTrayAsync());
        menu.Items.Add("Check for application updates", null, async (_, _) => await CheckForUpdatesAsync());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());
        System.Drawing.Icon trayIcon;
        try
        {
            var iconResource = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/WearOsPodcastManager.ico"));
            if (iconResource is null)
                throw new FileNotFoundException("The application icon resource could not be found.");
            using (iconResource.Stream)
                trayIcon = new System.Drawing.Icon(iconResource.Stream);
        }
        catch (Exception ex)
        {
            App.WriteLog("Could not load the custom notification-area icon; using the Windows fallback icon.", ex);
            trayIcon = (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone();
        }

        _trayIcon = new Forms.NotifyIcon
        {
            Text = "Pixel Watch Podcast Manager",
            Icon = trayIcon,
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized) return;
        Hide();
        _trayIcon?.ShowBalloonTip(1800, "Pixel Watch Podcast Manager",
            "The app is still running in the notification area.", Forms.ToolTipIcon.Info);
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowExit) return;
        e.Cancel = true;
        Hide();
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApplication()
    {
        _allowExit = true;
        _trayIcon?.Dispose();
        _trayIcon = null;
        Close();
    }

    private async Task PushLibraryFromTrayAsync()
    {
        RestoreFromTray();
        await PushLibraryAsync(confirm: true);
    }

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e) =>
        await CheckForUpdatesAsync();

    private async Task CheckForUpdatesAsync()
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApi);
            using var response = await UpdateHttp.SendAsync(request);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                MessageBox.Show("No published release is available yet.", "Check for updates");
                return;
            }

            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var tag = json.RootElement.TryGetProperty("tag_name", out var tagElement)
                ? tagElement.GetString() : null;
            if (string.IsNullOrWhiteSpace(tag))
                throw new InvalidDataException("GitHub did not provide a release version.");

            var remoteText = tag.Trim().TrimStart('v', 'V');
            if (!Version.TryParse(remoteText, out var remoteVersion))
                throw new InvalidDataException($"The release version '{tag}' is not valid.");

            if (remoteVersion <= CurrentVersion)
            {
                _availableUpdateVersion = null;
                _availableUpdateUrl = null;
                _availableUpdateAssetName = null;
                MessageBox.Show($"You are running the latest version ({CurrentVersion}).", "Check for updates");
                return;
            }

            string? assetUrl = null;
            string? assetName = null;
            if (json.RootElement.TryGetProperty("assets", out var assets)
                && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
                    var url = asset.TryGetProperty("browser_download_url", out var urlElement) ? urlElement.GetString() : null;
                    if (string.Equals(name, "PixelWatchPodcastManager-Setup.exe", StringComparison.OrdinalIgnoreCase)
                        && Uri.TryCreate(url, UriKind.Absolute, out var assetUri)
                        && assetUri.Scheme == Uri.UriSchemeHttps)
                    {
                        assetName = name;
                        assetUrl = url;
                        break;
                    }
                }
            }

            if (assetUrl is null || assetName is null)
                throw new InvalidDataException("The release does not contain PixelWatchPodcastManager-Setup.exe.");

            _availableUpdateVersion = remoteText;
            _availableUpdateUrl = assetUrl;
            _availableUpdateAssetName = assetName;

            if (MessageBox.Show(
                $"Pixel Watch Podcast Manager {remoteText} is available. You are running {CurrentVersion}.\n\nDownload and install it now? The app will close while the update installs.",
                "Update available", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                await StartUpdateAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not check for updates.\n\n{ex.Message}", "Update check failed",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task StartUpdateAsync()
    {
        if (string.IsNullOrWhiteSpace(_availableUpdateVersion)
            || string.IsNullOrWhiteSpace(_availableUpdateUrl)
            || string.IsNullOrWhiteSpace(_availableUpdateAssetName))
            throw new InvalidOperationException("No verified installer download is available. Check for updates again.");

        var version = _availableUpdateVersion;
        var installerPath = Path.Combine(Path.GetTempPath(), "PixelWatchPodcastManagerUpdate", _availableUpdateAssetName);
        try
        {
            SetStatus($"Downloading update {version}...");
            Directory.CreateDirectory(Path.GetDirectoryName(installerPath)!);
            if (File.Exists(installerPath)) File.Delete(installerPath);

            using (var response = await UpdateHttp.GetAsync(_availableUpdateUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync();
                await using var destination = new FileStream(installerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await source.CopyToAsync(destination);
                await destination.FlushAsync();
            }

            var installerInfo = new FileInfo(installerPath);
            if (!installerInfo.Exists || installerInfo.Length < 1_000_000)
                throw new InvalidDataException("The downloaded installer appears to be incomplete.");

            // The installer is configured for per-user installation; do not force elevation.
            var process = Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                UseShellExecute = true
            }) ?? throw new InvalidOperationException("Windows could not start the update installer.");

            _allowExit = true;
            _trayIcon?.Dispose();
            _trayIcon = null;
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            if (File.Exists(installerPath))
            {
                try { File.Delete(installerPath); } catch { }
            }
            SetStatus("Application update failed.");
            MessageBox.Show($"The update could not be downloaded or started. The application is still running.\n\n{ex.Message}",
                "Update failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Dashboard_Click(object s, RoutedEventArgs e) => SetPage("Dashboard", 0);
    private void Playlists_Click(object s, RoutedEventArgs e) => SetPage("Playlists", 1);
    private void Library_Click(object s, RoutedEventArgs e) => SetPage("Library", 2);
    private void Sync_Click(object s, RoutedEventArgs e) => SetPage("Watch & Sync", 3);
    private void Settings_Click(object s, RoutedEventArgs e) => SetPage("Settings", 4);

    private async void AddPlaylist_Click(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        var url = PlaylistUrl.Text.Trim();
        string title = string.Empty;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !(uri.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show("Enter a valid YouTube or YouTube Music playlist URL.");
            return;
        }

        SetBusy(true);
        try
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                EpisodeStatus.Text = "Retrieving playlist name from YouTube...";
                _ytDlp = CreateYtDlpService();
                title = await _ytDlp.GetPlaylistTitleAsync(url) ?? string.Empty;
                if (string.IsNullOrWhiteSpace(title))
                    throw new InvalidDataException("YouTube did not return a playlist name. Check the playlist URL and try again.");
            }

            _db.AddPlaylist(url, title);
            RefreshPlaylists();
            PlaylistUrl.Clear();

            EpisodeStatus.Text = "Playlist added.";
            SetStatus("Playlist added.");
            RefreshDashboard();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Could not add playlist"); }
        finally { SetBusy(false); }
    }

    private void RemovePlaylist_Click(object s, RoutedEventArgs e)
    {
        if (PlaylistGrid.SelectedItem is not Playlist playlist) return;
        if (MessageBox.Show($"Remove playlist '{playlist.Title}'? Already downloaded files will remain in your library.",
            "Confirm", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _db.RemovePlaylist(playlist.Id);
        RefreshPlaylists();
        RefreshEpisodes();
        RefreshDashboard();
    }

    private void TogglePlaylist_Click(object s, RoutedEventArgs e)
    {
        if (PlaylistGrid.SelectedItem is not Playlist playlist) return;
        _db.SetPlaylistEnabled(playlist.Id, !playlist.Enabled);
        RefreshPlaylists();
    }

    private void ScanLibrary_Click(object s, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_settings.LibraryPath);
            ReconcileMissingLibraryFiles();
            _library.Clear();
            foreach (var file in Directory.EnumerateFiles(_settings.LibraryPath, "*.mp3", SearchOption.AllDirectories))
            {
                var info = new FileInfo(file);
                _library.Add(new(info.Name, file, Math.Round(info.Length / 1024d / 1024d, 2), info.LastWriteTime));
            }
            LibraryGrid.Items.Refresh();
            LibraryPathLabel.Text = _settings.LibraryPath;
            SetStatus($"Found {_library.Count} MP3 files.");
            RefreshDashboard();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Library scan failed"); }
    }

    private int ReconcileMissingLibraryFiles()
    {
        Directory.CreateDirectory(_settings.LibraryPath);
        var root = Path.GetFullPath(_settings.LibraryPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var existing = Directory.EnumerateFiles(_settings.LibraryPath, "*.mp3", SearchOption.AllDirectories)
            .Select(Path.GetFullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var markedDeleted = 0;

        foreach (var episode in _db.GetEpisodes(includeDownloaded: true)
            .Where(item => string.Equals(item.Status, "Downloaded", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(item.LocalFilePath)))
        {
            var localPath = Path.GetFullPath(episode.LocalFilePath!);
            // Do not treat a changed library location as a user deletion.
            if (!localPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || existing.Contains(localPath))
                continue;

            _db.SetEpisodeStatus(episode.Id, "Deleted", error: "The local audio file was removed from the library.");
            var relative = Path.GetRelativePath(_settings.LibraryPath, localPath).Replace('\\', '/');
            var remote = _settings.WatchPath.TrimEnd('/') + "/" + relative;
            _db.QueueDeletion(localPath, remote, Path.GetFileName(localPath));
            QueuePodcastMetadataDeletion(episode.VideoId);
            markedDeleted++;
        }

        if (markedDeleted > 0) RefreshPending();
        return markedDeleted;
    }

    private void DeleteEpisode_Click(object s, RoutedEventArgs e)
    {
        var selected = LibraryGrid.SelectedItems.Cast<LibraryRow>().ToList();
        if (selected.Count == 0) return;
        if (MessageBox.Show($"Permanently delete {selected.Count} selected episode(s) from the PC and queue their watch copies for deletion?",
            "Confirm deletion", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        foreach (var item in selected)
        {
            try
            {
                var relative = Path.GetRelativePath(_settings.LibraryPath, item.FullPath).Replace('\\', '/');
                var remote = _settings.WatchPath.TrimEnd('/') + "/" + relative;
                File.Delete(item.FullPath);
                _db.SetEpisodeStatusByLocalPath(item.FullPath, "Deleted", "Deleted by the user.");
                _db.QueueDeletion(item.FullPath, remote, item.FileName);
                var matchingEpisode = _db.GetEpisodes().FirstOrDefault(episode =>
                    string.Equals(episode.LocalFilePath, item.FullPath, StringComparison.OrdinalIgnoreCase));
                if (matchingEpisode is not null) QueuePodcastMetadataDeletion(matchingEpisode.VideoId);
                _library.Remove(item);
            }
            catch (Exception ex) { MessageBox.Show($"Could not delete {item.FileName}: {ex.Message}"); }
        }
        RefreshPending();
        RefreshDashboard();
        SetStatus("Deleted locally and queued watch removals.");
    }


    private int DeleteOrphanedPlaylistEpisodes(IReadOnlyList<EpisodeRecord> episodes)
    {
        var deletedFiles = 0;
        var root = Path.GetFullPath(_settings.LibraryPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var episode in episodes)
        {
            if (string.IsNullOrWhiteSpace(episode.LocalFilePath)) continue;

            var localPath = Path.GetFullPath(episode.LocalFilePath);
            if (!localPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                continue;

            var relative = Path.GetRelativePath(_settings.LibraryPath, localPath).Replace('\\', '/');
            var remote = _settings.WatchPath.TrimEnd('/') + "/" + relative;

            if (File.Exists(localPath))
            {
                File.Delete(localPath);
                deletedFiles++;
            }

            _db.QueueDeletion(localPath, remote, Path.GetFileName(localPath));
            QueuePodcastMetadataDeletion(episode.VideoId);
        }

        if (episodes.Count > 0)
        {
            ScanLibrary_Click(this, new RoutedEventArgs());
            RefreshPending();
            RefreshEpisodes();
        }

        return deletedFiles;
    }

    private async void CheckPlaylists_Click(object s, RoutedEventArgs e) => await CheckEnabledPlaylistsAsync();

    private async Task CheckEnabledPlaylistsAsync(bool allEnabled = false, bool silent = false)
    {
        if (_busy) return;
        var selected = allEnabled ? null : PlaylistGrid.SelectedItem as Playlist;
        var playlists = selected is not null
            ? new[] { selected }
            : _db.GetPlaylists().Where(p => p.Enabled).ToArray();

        if (playlists.Length == 0)
        {
            EpisodeStatus.Text = "Select a playlist or add and enable at least one playlist.";
            return;
        }

        SetBusy(true);
        var addedTotal = 0;
        var removedTotal = 0;
        var deletedFilesTotal = 0;
        try
        {
            _ytDlp = new YtDlpService(SettingsYtDlpPath.Text.Trim(), SettingsFfmpegPath.Text.Trim(), _settings.NodePath, _settings.BgutilServerPath);
            foreach (var playlist in playlists)
            {
                EpisodeStatus.Text = $"Checking: {playlist.Title}";
                SetStatus($"Checking playlist {playlist.Title}...");
                var videos = await _ytDlp.GetPlaylistVideosAsync(playlist.Url);
                if (string.Equals(playlist.Title, "YouTube playlist", StringComparison.OrdinalIgnoreCase))
                {
                    var actualTitle = await _ytDlp.GetPlaylistTitleAsync(playlist.Url);
                    if (!string.IsNullOrWhiteSpace(actualTitle))
                        _db.UpdatePlaylistTitle(playlist.Id, actualTitle);
                }
                var added = _db.AddDiscoveredEpisodes(playlist.Id, videos);
                var removed = _db.RemoveMissingPlaylistEpisodes(playlist.Id, videos.Select(video => video.VideoId));
                var deletedFiles = DeleteOrphanedPlaylistEpisodes(removed);
                _db.UpdatePlaylistChecked(playlist.Id);
                addedTotal += added;
                removedTotal += removed.Count;
                deletedFilesTotal += deletedFiles;
            }

            RefreshPlaylists();
            RefreshEpisodes();
            EpisodeStatus.Text = $"Playlist check complete. New videos: {addedTotal}; removed from all tracked playlists: {removedTotal}; PC files deleted: {deletedFilesTotal}; watch deletions queued: {removedTotal}.";
            SetStatus(EpisodeStatus.Text);
            RefreshDashboard();
        }
        catch (Exception ex)
        {
            EpisodeStatus.Text = ex.Message;
            SetStatus("Playlist check failed.");
            if (!silent) MessageBox.Show(ex.Message, "Could not check playlists");
        }
        finally { SetBusy(false); }
    }

    private async void DownloadNew_Click(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        await DownloadEpisodesAsync(_db.GetEpisodes(false));
    }

    private async void DownloadSelected_Click(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        var selected = EpisodeGrid.SelectedItems.Cast<EpisodeRecord>()
            .Where(episode => !string.Equals(episode.Status, "Downloaded", StringComparison.OrdinalIgnoreCase)).ToList();
        if (selected.Count == 0)
        {
            EpisodeStatus.Text = "Select one or more episodes that have not been downloaded.";
            return;
        }
        await DownloadEpisodesAsync(selected);
    }

    private async void DownloadSyncSelected_Click(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        var selected = EpisodeGrid.SelectedItems.Cast<EpisodeRecord>().ToList();
        if (selected.Count == 0)
        {
            EpisodeStatus.Text = "Select one or more videos to download and sync.";
            return;
        }

        var pending = selected.Where(episode =>
            !string.Equals(episode.Status, "Downloaded", StringComparison.OrdinalIgnoreCase)).ToList();
        if (pending.Count > 0)
            await DownloadEpisodesAsync(pending);

        var selectedIds = selected.Select(episode => episode.Id).ToHashSet();
        var current = _db.GetEpisodes().Where(episode => selectedIds.Contains(episode.Id)).ToList();
        await SyncSelectedEpisodesAsync(current);
    }

    private async Task SyncSelectedEpisodesAsync(IReadOnlyList<EpisodeRecord> episodes)
    {
        var ready = episodes.Where(episode =>
            string.Equals(episode.Status, "Downloaded", StringComparison.OrdinalIgnoreCase)).ToList();
        if (ready.Count == 0)
        {
            EpisodeStatus.Text = "None of the selected videos has a downloaded MP3 to sync.";
            return;
        }

        SetBusy(true);
        var transferred = 0;
        var skipped = 0;
        var failed = 0;
        try
        {
            _adb = new AdbService(SettingsAdbPath.Text.Trim());
            var watchListing = await _adb.ListWatchFilesAsync(SettingsWatchPath.Text.Trim());
            var watchPaths = watchListing.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(path => path.Trim()).Where(path => path.StartsWith('/'))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var episode in ready)
            {
                try
                {
                    var local = episode.LocalFilePath;
                    if (string.IsNullOrWhiteSpace(local) || !File.Exists(local))
                    {
                        var folder = Path.Combine(_settings.LibraryPath, MakeSafeFolderName(episode.PlaylistTitle));
                        local = Directory.Exists(folder)
                            ? Directory.EnumerateFiles(folder, "*.mp3").FirstOrDefault(path =>
                                Path.GetFileNameWithoutExtension(path).EndsWith($"[{episode.VideoId}]", StringComparison.OrdinalIgnoreCase))
                            : null;
                    }
                    if (string.IsNullOrWhiteSpace(local) || !File.Exists(local))
                        throw new FileNotFoundException("The downloaded MP3 could not be found on the PC.");

                    var relative = Path.GetRelativePath(_settings.LibraryPath, local).Replace('\\', '/');
                    var remote = _settings.WatchPath.TrimEnd('/') + "/" + relative;
                    if (watchPaths.Contains(remote))
                    {
                        skipped++;
                    }
                    else
                    {
                        await _adb.PushFileAsync(local, remote);
                        watchPaths.Add(remote);
                        transferred++;
                    }

                    var metadataEpisode = _db.GetEpisodes()
                        .FirstOrDefault(item => string.Equals(item.VideoId, episode.VideoId, StringComparison.OrdinalIgnoreCase));
                    if (metadataEpisode is not null)
                        await SyncEpisodeMetadataAsync(metadataEpisode, watchPaths);
                }
                catch (Exception ex)
                {
                    failed++;
                    EpisodeStatus.Text = $"{episode.Title}: {ex.Message}";
                }
            }

            await RefreshWatchAfterDelete();
            EpisodeStatus.Text = $"Selected sync complete. Audio transferred: {transferred}; already on watch: {skipped}; metadata and thumbnails synchronized where available; failed: {failed}.";
            SetStatus(EpisodeStatus.Text);
        }
        catch (Exception ex)
        {
            EpisodeStatus.Text = ex.Message;
            SetStatus("Selected video sync failed.");
        }
        finally { SetBusy(false); }
    }

    private void QueuePodcastMetadataDeletion(string videoId)
    {
        if (string.IsNullOrWhiteSpace(videoId)) return;
        var packageRoot = new PodcastMetadataExporter().PackageRoot(_settings.LibraryPath);
        foreach (var relative in new[]
        {
            $"{PodcastMetadataExporter.MetadataFolderName}/episodes/{videoId}.json",
            $"{PodcastMetadataExporter.MetadataFolderName}/thumbnails/{videoId}.jpg"
        })
        {
            var local = Path.Combine(_settings.LibraryPath,
                relative.Replace('/', Path.DirectorySeparatorChar));
            var remote = _settings.WatchPath.TrimEnd('/') + "/" + relative;
            _db.QueueDeletion(local, remote, Path.GetFileName(local));
            if (File.Exists(local)) File.Delete(local);
        }

        var cached = Path.Combine(packageRoot, "thumbnail-cache", videoId + ".jpg");
        if (File.Exists(cached)) File.Delete(cached);
    }

    private async Task SyncEpisodeMetadataAsync(EpisodeRecord episode, HashSet<string> watchPaths)
    {
        _ytDlp ??= new YtDlpService(
            SettingsYtDlpPath.Text.Trim(), SettingsFfmpegPath.Text.Trim(),
            _settings.NodePath, _settings.BgutilServerPath);

        var exporter = new PodcastMetadataExporter();
        var packageFiles = await exporter.ExportEpisodeAsync(
            episode, _settings.LibraryPath, _ytDlp);

        foreach (var localFile in packageFiles)
        {
            var relative = Path.GetRelativePath(_settings.LibraryPath, localFile).Replace('\\', '/');
            var remote = _settings.WatchPath.TrimEnd('/') + "/" + relative;
            if (watchPaths.Contains(remote)) continue;

            await _adb.PushFileAsync(localFile, remote);
            watchPaths.Add(remote);
        }
    }

    private void DeleteSelectedVideos_Click(object sender, RoutedEventArgs e)
    {
        var selected = EpisodeGrid.SelectedItems.Cast<EpisodeRecord>().ToList();
        if (selected.Count == 0) return;
        if (MessageBox.Show($"Delete {selected.Count} selected video record(s), remove any downloaded PC files, and queue matching watch deletions?",
            "Confirm video deletion", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        foreach (var episode in selected)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(episode.LocalFilePath))
                {
                    var local = episode.LocalFilePath;
                    var relative = Path.GetRelativePath(_settings.LibraryPath, local).Replace('\\', '/');
                    if (!relative.StartsWith("..", StringComparison.Ordinal))
                    {
                        var remote = _settings.WatchPath.TrimEnd('/') + "/" + relative;
                        _db.QueueDeletion(local, remote, Path.GetFileName(local));
                    }
                    QueuePodcastMetadataDeletion(episode.VideoId);
                    if (File.Exists(local)) File.Delete(local);
                }
                _db.DeleteEpisode(episode.Id);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not delete '{episode.Title}': {ex.Message}", "Video deletion failed");
            }
        }

        RefreshEpisodes();
        RefreshPending();
        ScanLibrary_Click(this, new RoutedEventArgs());
        RefreshDashboard();
        SetStatus("Selected videos deleted; downloaded watch copies queued for removal.");
    }

    private async Task DownloadEpisodesAsync(IReadOnlyList<EpisodeRecord> episodes)
    {
        if (episodes.Count == 0)
        {
            EpisodeStatus.Text = "There are no new episodes to download. Check your playlists first.";
            return;
        }

        SetBusy(true);
        var succeeded = 0;
        var failed = 0;
        try
        {
            _ytDlp = new YtDlpService(SettingsYtDlpPath.Text.Trim(), SettingsFfmpegPath.Text.Trim(), _settings.NodePath, _settings.BgutilServerPath);
            foreach (var episode in episodes)
            {
                var folder = Path.Combine(_settings.LibraryPath, MakeSafeFolderName(episode.PlaylistTitle));
                try
                {
                    _db.SetEpisodeStatus(episode.Id, "Downloading", error: null);
                    RefreshEpisodes();
                    EpisodeStatus.Text = $"Downloading {episode.Title}";
                    SetStatus(EpisodeStatus.Text);

                    var progress = new Progress<string>(line =>
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                            EpisodeStatus.Text = $"{episode.Title}: {line}";
                    });

                    await _ytDlp.DownloadAudioAsync(
                        episode.WebpageUrl, folder, _settings.Mp3BitrateKbps, progress);

                    var downloaded = Directory.EnumerateFiles(folder, "*.mp3", SearchOption.TopDirectoryOnly)
                        .FirstOrDefault(path => Path.GetFileNameWithoutExtension(path)
                            .EndsWith($"[{episode.VideoId}]", StringComparison.OrdinalIgnoreCase));

                    if (downloaded is null)
                        throw new FileNotFoundException("yt-dlp completed but the expected MP3 file was not found.");

                    _db.SetEpisodeStatus(episode.Id, "Downloaded", downloaded);
                    succeeded++;
                }
                catch (Exception ex)
                {
                    _db.SetEpisodeStatus(episode.Id, "Failed", error: ex.Message);
                    failed++;
                }
                RefreshEpisodes();
            }

            ScanLibrary_Click(this, new RoutedEventArgs());
            EpisodeStatus.Text = $"Downloads finished. Successful: {succeeded}; failed: {failed}.";
            SetStatus(EpisodeStatus.Text);
            RefreshDashboard();
        }
        finally { SetBusy(false); }
    }

    private static string MakeSafeFolderName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "YouTube Playlist" : safe;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        CheckPlaylistsButton.IsEnabled = !busy;
        DownloadNewButton.IsEnabled = !busy;
        DownloadSelectedButton.IsEnabled = !busy;
    }

    private string? PromptForValue(string title, string prompt, string initialValue = "", bool secret = false)
    {
        var dialog = new Window
        {
            Title = title,
            Owner = this,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(25, 31, 43)),
            Foreground = System.Windows.Media.Brushes.White,
            ShowInTaskbar = false
        };

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = prompt,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
            Foreground = System.Windows.Media.Brushes.White
        });

        System.Windows.Controls.TextBox? textBox = null;
        System.Windows.Controls.PasswordBox? passwordBox = null;
        if (secret)
        {
            passwordBox = new System.Windows.Controls.PasswordBox
            {
                Padding = new Thickness(8),
                MaxLength = 6,
                Margin = new Thickness(0, 0, 0, 14)
            };
            panel.Children.Add(passwordBox);
        }
        else
        {
            textBox = new System.Windows.Controls.TextBox
            {
                Text = initialValue,
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 14)
            };
            panel.Children.Add(textBox);
        }

        var buttons = new WrapPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var cancel = new System.Windows.Controls.Button { Content = "Cancel", MinWidth = 85, IsCancel = true };
        var ok = new System.Windows.Controls.Button { Content = "Continue", MinWidth = 85, IsDefault = true };
        ok.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => { if (secret) passwordBox?.Focus(); else textBox?.Focus(); };

        return dialog.ShowDialog() == true
            ? secret ? passwordBox?.Password : textBox?.Text
            : null;
    }

    private async void PairWatch_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _adb = new AdbService(SettingsAdbPath.Text.Trim());
            SetStatus("Searching for the watch's wireless pairing service...");
            var services = await _adb.GetMdnsServicesAsync();
            var pairingEndpoints = AdbService.ParseMdnsEndpoints(services, "_adb-tls-pairing._tcp");

            string? pairingEndpoint;
            if (pairingEndpoints.Count == 1)
            {
                pairingEndpoint = pairingEndpoints[0];
            }
            else if (pairingEndpoints.Count > 1)
            {
                pairingEndpoint = PromptForValue("Select watch pairing endpoint",
                    "Multiple pairing services were found. Enter the IP address and pairing port for the intended watch:\n"
                    + string.Join("\n", pairingEndpoints));
            }
            else
            {
                pairingEndpoint = PromptForValue("Pair new watch",
                    "No pairing service was found automatically. On the watch, open Settings → Developer options → Wireless debugging → Pair new device, then enter the IP address and pairing port shown there (IP:port).");
            }

            if (string.IsNullOrWhiteSpace(pairingEndpoint)) return;
            var code = PromptForValue("Wireless debugging code",
                "Enter the six-digit pairing code shown on the watch.", secret: true);
            if (string.IsNullOrWhiteSpace(code)) return;
            if (code.Length != 6 || code.Any(character => !char.IsDigit(character)))
            {
                MessageBox.Show("The pairing code must contain exactly six digits.", "Invalid pairing code",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetStatus("Pairing with watch...");
            await _adb.PairAsync(pairingEndpoint, code);

            // Pairing and debugging use different ports. Wait for the separate
            // connect service to appear rather than reusing the pairing port.
            string? connectEndpoint = null;
            for (var attempt = 0; attempt < 15; attempt++)
            {
                var currentServices = await _adb.GetMdnsServicesAsync();
                var connectEndpoints = AdbService.ParseMdnsEndpoints(currentServices, "_adb-tls-connect._tcp");
                if (connectEndpoints.Count == 1)
                {
                    connectEndpoint = connectEndpoints[0];
                    break;
                }
                if (connectEndpoints.Count > 1)
                {
                    connectEndpoint = PromptForValue("Select debugging endpoint",
                        "Multiple debugging services were found. Enter the IP address and debugging port for this watch:\n"
                        + string.Join("\n", connectEndpoints));
                    break;
                }
                await Task.Delay(TimeSpan.FromSeconds(1));
            }

            if (string.IsNullOrWhiteSpace(connectEndpoint))
            {
                connectEndpoint = PromptForValue("Wireless debugging endpoint",
                    "Pairing succeeded, but ADB could not discover the separate debugging endpoint. Enter the IP address and debugging port shown on the watch's Wireless debugging screen (IP:port).");
            }
            if (string.IsNullOrWhiteSpace(connectEndpoint)) return;

            SetStatus("Connecting to watch...");
            await _adb.ConnectAsync(connectEndpoint);
            var watch = await _adb.GetConnectedWatchInfoAsync();
            if (watch is null)
                throw new InvalidOperationException("ADB pairing completed, but the watch did not appear as an authorized connected device.");

            await RefreshWatchAfterDelete();
            await RefreshDashboardWatchStatusAsync();
            SetStatus($"Paired and connected to {watch.Model}.");
            MessageBox.Show($"Wireless debugging is paired and connected to {watch.Model}.",
                "Watch connected", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            SetStatus("Wireless pairing failed.");
            MessageBox.Show(ex.Message, "Could not pair watch", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void DiscoverWatch_Click(object s, RoutedEventArgs e)
    {
        try
        {
            _adb = new AdbService(SettingsAdbPath.Text.Trim());
            var result = await _adb.DiscoverAsync();
            WatchStatus.Text = result;
            SetStatus("ADB discovery complete.");
            await RefreshDashboardWatchStatusAsync();
        }
        catch (Exception ex) { WatchStatus.Text = ex.Message; SetStatus("ADB discovery failed."); }
    }

    private async void RefreshWatch_Click(object s, RoutedEventArgs e)
    {
        try
        {
            _adb = new AdbService(SettingsAdbPath.Text.Trim());
            await RefreshWatchAfterDelete();
            SetStatus("Watch file listing refreshed.");
        }
        catch (Exception ex) { WatchStatus.Text = ex.Message; SetStatus("Watch scan failed."); }
    }

    private async void PushLibrary_Click(object s, RoutedEventArgs e) => await PushLibraryAsync(confirm: true);

    private async Task PushLibraryAsync(bool confirm, bool silent = false)
    {
        if (_busy) return;
        if (!Directory.Exists(_settings.LibraryPath))
        {
            if (!silent) MessageBox.Show("The configured podcast library folder does not exist.", "Library not found");
            return;
        }

        var pendingDeletions = _db.GetPendingDeletions();
        if (confirm && MessageBox.Show(
            $"Push every MP3 missing from the connected watch and remove {pendingDeletions.Count} queued file(s)? Existing files will be left untouched.",
            "Confirm watch sync", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        SetBusy(true);
        var transferred = 0;
        var failed = 0;
        try
        {
            _adb = new AdbService(SettingsAdbPath.Text.Trim());
            var watchListing = await _adb.ListWatchFilesAsync(SettingsWatchPath.Text.Trim());
            var watchPaths = watchListing.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(path => path.Trim()).Where(path => path.StartsWith('/'))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var localFiles = Directory.EnumerateFiles(_settings.LibraryPath, "*.mp3", SearchOption.AllDirectories).ToList();
            var episodesByPath = _db.GetEpisodes()
                .Where(item => !string.IsNullOrWhiteSpace(item.LocalFilePath))
                .GroupBy(item => Path.GetFullPath(item.LocalFilePath!), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

            // Apply queued removals before pushing files so deleted episodes cannot be restored to the watch.
            foreach (var deletion in pendingDeletions)
            {
                try
                {
                    await _adb.DeleteRemoteFileAsync(deletion.RemotePath);
                    _db.ResolveDeletion(deletion.Id);
                }
                catch (Exception ex)
                {
                    failed++;
                    WatchStatus.Text = $"Could not remove {deletion.FileName} from the watch — {ex.Message}";
                }
            }
            RefreshPending();
            for (var index = 0; index < localFiles.Count; index++)
            {
                var local = localFiles[index];
                var relative = Path.GetRelativePath(_settings.LibraryPath, local).Replace('\\', '/');
                var remote = _settings.WatchPath.TrimEnd('/') + "/" + relative;
                try
                {
                    if (!watchPaths.Contains(remote))
                    {
                        WatchStatus.Text = $"Transferring {index + 1} of {localFiles.Count}: {Path.GetFileName(local)}";
                        await _adb.PushFileAsync(local, remote);
                        watchPaths.Add(remote);
                        transferred++;
                    }

                    if (episodesByPath.TryGetValue(Path.GetFullPath(local), out var episode))
                    {
                        WatchStatus.Text = $"Syncing podcast artwork: {episode.Title}";
                        await SyncEpisodeMetadataAsync(episode, watchPaths);
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    WatchStatus.Text = $"Failed: {Path.GetFileName(local)} — {ex.Message}";
                }
            }

            await RefreshWatchAfterDelete();
            SetStatus($"Watch sync complete. Transferred: {transferred}; failed: {failed}.");
        }
        catch (Exception ex)
        {
            if (!silent) MessageBox.Show(ex.Message, "Watch sync failed");
            SetStatus("Watch sync failed.");
        }
        finally { SetBusy(false); }
    }

    private async Task RefreshWatchAfterDelete()
    {
        var result = await _adb.ListWatchFilesAsync(SettingsWatchPath.Text.Trim());
        var rows = result.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim()).Where(x => x.StartsWith('/'))
            .Select(x => new WatchFileRow(Path.GetFileName(x), x)).ToList();
        WatchGrid.ItemsSource = rows;
        WatchStatus.Text = $"Found {rows.Count} file(s) on the watch.";
    }

    private async void DeleteWatchFiles_Click(object s, RoutedEventArgs e)
    {
        var selected = WatchGrid.SelectedItems.Cast<WatchFileRow>().ToList();
        if (selected.Count == 0) return;
        if (MessageBox.Show($"Permanently remove {selected.Count} selected file(s) from the Pixel Watch?",
            "Confirm watch deletion", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            _adb = new AdbService(SettingsAdbPath.Text.Trim());
            foreach (var item in selected) await _adb.DeleteRemoteFileAsync(item.RemotePath);
            await RefreshWatchAfterDelete();
            SetStatus("Selected watch files deleted.");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Watch deletion failed"); }
    }

    private async void ApplyDeletions_Click(object s, RoutedEventArgs e)
    {
        var pending = _db.GetPendingDeletions();
        if (pending.Count == 0) { SetStatus("No pending watch deletions."); return; }
        if (MessageBox.Show($"Remove {pending.Count} queued file(s) from the Pixel Watch? This cannot be undone on the watch.",
            "Confirm watch deletion", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        try
        {
            _adb = new AdbService(SettingsAdbPath.Text.Trim());
            foreach (var item in pending)
            {
                await _adb.DeleteRemoteFileAsync(item.RemotePath);
                _db.ResolveDeletion(item.Id);
            }
            RefreshPending();
            RefreshDashboard();
            SetStatus("Pending watch deletions processed.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Watch deletion failed");
            SetStatus("Some watch deletions remain queued.");
            RefreshPending();
        }
    }

    private void ConfigurePlaylistTimer()
    {
        _playlistTimer.Stop();
        if (!_settings.AutoCheckEnabled) return;
        _playlistTimer.Interval = TimeSpan.FromHours(Math.Max(1, _settings.CheckIntervalHours));
        _playlistTimer.Tick -= PlaylistTimer_Tick;
        _playlistTimer.Tick += PlaylistTimer_Tick;
        _playlistTimer.Start();
    }

    private async void PlaylistTimer_Tick(object? sender, EventArgs e)
    {
        _playlistTimer.Stop();
        try { await CheckEnabledPlaylistsAsync(allEnabled: true); }
        finally { if (_settings.AutoCheckEnabled) _playlistTimer.Start(); }
    }

    private void SaveSettings_Click(object s, RoutedEventArgs e)
    {
        _settings.LibraryPath = SettingsLibraryPath.Text.Trim();
        _settings.AdbPath = SettingsAdbPath.Text.Trim();
        _settings.PythonPath = SettingsYtDlpPath.Text.Trim();
        _settings.FfmpegPath = SettingsFfmpegPath.Text.Trim();
        _settings.AutoCheckEnabled = SettingsAutoCheck.IsChecked == true;
        if (!int.TryParse(SettingsCheckIntervalHours.Text.Trim(), out var interval) || interval < 1 || interval > 168)
        {
            MessageBox.Show("Check interval must be between 1 and 168 hours.", "Invalid interval");
            return;
        }
        _settings.CheckIntervalHours = interval;
        _settings.WatchPath = SettingsWatchPath.Text.Trim();
        if (SettingsBitrate.SelectedItem is ComboBoxItem item && int.TryParse(item.Content.ToString(), out var bitrate))
            _settings.Mp3BitrateKbps = bitrate;

        _settingsService.Save(_settings);
        ConfigureWatchMonitor();
        _playlistTimer.Stop();
        _playlistTimer.Interval = TimeSpan.FromHours(_settings.CheckIntervalHours);
        if (_settings.AutoCheckEnabled) _playlistTimer.Start();
        _adb = new AdbService(_settings.AdbPath);
        _ytDlp = CreateYtDlpService();
        LibraryPathLabel.Text = _settings.LibraryPath;
        SetStatus("Settings saved.");
    }
}
