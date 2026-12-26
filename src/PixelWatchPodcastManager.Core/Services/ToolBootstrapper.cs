using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;

namespace PixelWatchPodcastManager.Core.Services;

public sealed record ToolInstallResult(string AdbPath, string YtDlpPath, string FfmpegPath, string PythonPath, string NodePath, string BgutilServerPath);

public sealed class ToolBootstrapper
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(20) };
    private readonly string _toolsRoot;

    public ToolBootstrapper(string? toolsRoot = null)
    {
        _toolsRoot = toolsRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PixelWatchPodcastManager", "Tools");
    }

    public string ToolsRoot => _toolsRoot;
    public bool IsAdbInstalled => File.Exists(Path.Combine(_toolsRoot, "platform-tools", "adb.exe"));
    public bool IsYtDlpInstalled =>
        File.Exists(Path.Combine(_toolsRoot, "python", "python.exe")) &&
        File.Exists(Path.Combine(_toolsRoot, "python", "Lib", "site-packages", "yt_dlp", "__main__.py")) &&
        Directory.Exists(Path.Combine(_toolsRoot, "python", "Lib", "site-packages")) &&
        Directory.EnumerateDirectories(Path.Combine(_toolsRoot, "python", "Lib", "site-packages"), "bgutil_ytdlp_pot_provider-*.dist-info").Any() &&
        Directory.EnumerateDirectories(Path.Combine(_toolsRoot, "python", "Lib", "site-packages"), "yt_dlp_getpot_wpc-*.dist-info").Any();
    public bool IsFfmpegInstalled => Directory.Exists(Path.Combine(_toolsRoot, "ffmpeg"))
        && Directory.EnumerateFiles(Path.Combine(_toolsRoot, "ffmpeg"), "ffmpeg.exe", SearchOption.AllDirectories).Any();

    public async Task<ToolInstallResult> InstallMissingAsync(IProgress<string>? progress = null, CancellationToken token = default)
    {
        Directory.CreateDirectory(_toolsRoot);
        var adb = Path.Combine(_toolsRoot, "platform-tools", "adb.exe");
        var python = Path.Combine(_toolsRoot, "python", "python.exe");
        var node = Path.Combine(_toolsRoot, "node", "node.exe");
        var server = Path.Combine(_toolsRoot, "bgutil-ytdlp-pot-provider", "server");

        if (!IsAdbInstalled)
        {
            progress?.Report("Downloading Android Platform Tools (ADB)...");
            var archive = Path.Combine(_toolsRoot, "platform-tools-download.zip");
            await DownloadAndExtractAsync("https://dl.google.com/android/repository/platform-tools-latest-windows.zip", archive, _toolsRoot, token);
            TryDelete(archive);
        }

        if (!IsYtDlpInstalled)
        {
            progress?.Report("Installing isolated Python runtime...");
            await InstallPythonAsync(python, token);
            progress?.Report("Installing yt-dlp and both YouTube PO-token providers...");
            await RunProcessAsync(python, new[] { "-m", "pip", "install", "--upgrade", "pip" }, Path.GetDirectoryName(python)!, token);
            await RunProcessAsync(python, new[] { "-m", "pip", "install", "--upgrade", "yt-dlp[default]", "bgutil-ytdlp-pot-provider", "yt-dlp-getpot-wpc" }, Path.GetDirectoryName(python)!, token);
        }

        if (!File.Exists(node) || !File.Exists(Path.Combine(server, "build", "generate_once.js")))
        {
            progress?.Report("Installing local Node.js runtime and building bgutil token generator...");
            await InstallNodeAndBgutilAsync(node, server, token);
        }

        if (!IsFfmpegInstalled)
        {
            progress?.Report("Downloading FFmpeg essentials build...");
            var archive = Path.Combine(_toolsRoot, "ffmpeg-download.zip");
            await DownloadFileAsync("https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip", archive, token);
            var extraction = Path.Combine(_toolsRoot, "ffmpeg-extract");
            if (Directory.Exists(extraction)) Directory.Delete(extraction, recursive: true);
            Directory.CreateDirectory(extraction);
            ZipFile.ExtractToDirectory(archive, extraction, overwriteFiles: true);
            var sourceBin = Directory.GetDirectories(extraction, "bin", SearchOption.AllDirectories).FirstOrDefault();
            if (sourceBin is null || !File.Exists(Path.Combine(sourceBin, "ffmpeg.exe")))
                throw new InvalidDataException("The FFmpeg archive did not contain ffmpeg.exe.");
            var destination = Path.Combine(_toolsRoot, "ffmpeg", "bin");
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.EnumerateFiles(sourceBin))
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
            Directory.Delete(extraction, recursive: true);
            TryDelete(archive);
        }

        var ffmpeg = Path.Combine(_toolsRoot, "ffmpeg", "bin");
        if (!File.Exists(adb) || !IsYtDlpInstalled || !File.Exists(node)
            || !File.Exists(Path.Combine(server, "build", "generate_once.js"))
            || !File.Exists(Path.Combine(ffmpeg, "ffmpeg.exe")))
            throw new InvalidDataException("One or more required tools or PO-token providers failed installation.");

        // A final import check catches broken/incomplete package installs before the app attempts a download.
        await RunProcessAsync(python, new[] { "-m", "yt_dlp", "--version" }, Path.GetDirectoryName(python)!, token);
        await RunProcessAsync(python, new[] { "-m", "pip", "show", "bgutil-ytdlp-pot-provider", "yt-dlp-getpot-wpc" }, Path.GetDirectoryName(python)!, token);
        return new ToolInstallResult(adb, python, ffmpeg, python, node, server);
    }

    private async Task InstallPythonAsync(string pythonPath, CancellationToken token)
    {
        var directory = Path.GetDirectoryName(pythonPath)!;
        Directory.CreateDirectory(directory);
        var archive = Path.Combine(_toolsRoot, "python-embed.zip");
        await DownloadFileAsync("https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip", archive, token);
        ZipFile.ExtractToDirectory(archive, directory, overwriteFiles: true);
        TryDelete(archive);

        var pth = Directory.GetFiles(directory, "python*._pth").SingleOrDefault()
            ?? throw new InvalidDataException("Python embedded distribution did not include its ._pth configuration.");
        var lines = File.ReadAllLines(pth).Where(line => !line.TrimStart().StartsWith("#import site", StringComparison.Ordinal)).ToList();
        if (!lines.Any(line => line.Trim().Equals("import site", StringComparison.Ordinal)))
            lines.Add("import site");
        if (!lines.Any(line => line.Trim().Equals("Lib\\site-packages", StringComparison.OrdinalIgnoreCase)))
            lines.Add("Lib\\site-packages");
        File.WriteAllLines(pth, lines);

        var getPip = Path.Combine(directory, "get-pip.py");
        await DownloadFileAsync("https://bootstrap.pypa.io/get-pip.py", getPip, token);
        await RunProcessAsync(pythonPath, new[] { getPip, "--no-warn-script-location" }, directory, token);
        TryDelete(getPip);
    }

    private async Task InstallNodeAndBgutilAsync(string nodePath, string serverPath, CancellationToken token)
    {
        var nodeDirectory = Path.GetDirectoryName(nodePath)!;
        Directory.CreateDirectory(nodeDirectory);
        var nodeArchive = Path.Combine(_toolsRoot, "node-win-x64.zip");
        await DownloadFileAsync("https://nodejs.org/dist/v22.14.0/node-v22.14.0-win-x64.zip", nodeArchive, token);
        var nodeExtract = Path.Combine(_toolsRoot, "node-extract");
        if (Directory.Exists(nodeExtract)) Directory.Delete(nodeExtract, true);
        Directory.CreateDirectory(nodeExtract);
        ZipFile.ExtractToDirectory(nodeArchive, nodeExtract, overwriteFiles: true);
        var nodeRoot = Directory.GetDirectories(nodeExtract).Single();
        foreach (var entry in Directory.EnumerateFileSystemEntries(nodeRoot))
        {
            var target = Path.Combine(nodeDirectory, Path.GetFileName(entry));
            if (Directory.Exists(entry))
            {
                if (Directory.Exists(target)) Directory.Delete(target, true);
                CopyDirectory(entry, target);
            }
            else File.Copy(entry, target, true);
        }
        Directory.Delete(nodeExtract, true);
        TryDelete(nodeArchive);

        var sourceArchive = Path.Combine(_toolsRoot, "bgutil-source.zip");
        await DownloadFileAsync("https://github.com/Brainicism/bgutil-ytdlp-pot-provider/archive/refs/tags/2.0.2.zip", sourceArchive, token);
        var sourceExtract = Path.Combine(_toolsRoot, "bgutil-extract");
        if (Directory.Exists(sourceExtract)) Directory.Delete(sourceExtract, true);
        Directory.CreateDirectory(sourceExtract);
        ZipFile.ExtractToDirectory(sourceArchive, sourceExtract, overwriteFiles: true);
        var sourceRoot = Directory.GetDirectories(sourceExtract).Single();
        var sourceServer = Path.Combine(sourceRoot, "server");
        if (!Directory.Exists(sourceServer)) throw new InvalidDataException("The bgutil release archive did not contain its server folder.");
        if (Directory.Exists(Path.GetDirectoryName(serverPath)!)) Directory.Delete(Path.GetDirectoryName(serverPath)!, true);
        Directory.CreateDirectory(Path.GetDirectoryName(serverPath)!);
        CopyDirectory(sourceServer, serverPath);
        Directory.Delete(sourceExtract, true);
        TryDelete(sourceArchive);

        var npm = Path.Combine(nodeDirectory, "npm.cmd");
        await RunProcessAsync("cmd.exe", new[] { "/d", "/c", npm, "ci", "--no-audit", "--no-fund" }, serverPath, token);
        await RunProcessAsync("cmd.exe", new[] { "/d", "/c", npm, "exec", "--", "tsc" }, serverPath, token);
    }

    private static async Task RunProcessAsync(string executable, IEnumerable<string> arguments, string workingDirectory, CancellationToken token)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {Path.GetFileName(executable)}.");
        var stdout = process.StandardOutput.ReadToEndAsync(token);
        var stderr = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        var output = await stdout;
        var error = await stderr;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{Path.GetFileName(executable)} failed (exit {process.ExitCode}). {output}\n{error}");
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
        foreach (var directory in Directory.EnumerateDirectories(source))
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }

    private static async Task DownloadAndExtractAsync(string url, string archive, string destination, CancellationToken token)
    {
        await DownloadFileAsync(url, archive, token);
        ZipFile.ExtractToDirectory(archive, destination, overwriteFiles: true);
    }

    private static async Task DownloadFileAsync(string url, string destination, CancellationToken token)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await input.CopyToAsync(output, token);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
    }
}