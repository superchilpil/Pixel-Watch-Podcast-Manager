using System.Diagnostics;

namespace PixelWatchPodcastManager.Core.Services;

public sealed record WatchDeviceInfo(string Serial, string Model, string Device, string Manufacturer);

public sealed class AdbService
{
    private readonly string _adbPath;

    public AdbService(string adbPath) => _adbPath = adbPath;
    public bool Available => File.Exists(_adbPath);

    // ADB's shell parses remote paths as shell syntax. Quote each path so
    // parentheses, ampersands, apostrophes, spaces and other special characters
    // are treated as literal filename characters.
    private static string ShellQuote(string value) =>
        "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private async Task<string> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
    {
        if (!Available)
            throw new FileNotFoundException("ADB executable not found. Set its path in Settings.", _adbPath);

        var startInfo = new ProcessStartInfo(_adbPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start ADB.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync(token);
        var stderrTask = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"ADB exited with code {process.ExitCode}: {stderr}");

        return stdout;
    }

    // Kept for callers that need a simple ADB invocation; command arguments are tokenized safely.
    public Task<string> RunAsync(string arguments, CancellationToken token = default) =>
        RunAsync(Tokenize(arguments), token);

    private static IReadOnlyList<string> Tokenize(string commandLine)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;

        foreach (var character in commandLine)
        {
            if (character == '"')
            {
                quoted = !quoted;
            }
            else if (char.IsWhiteSpace(character) && !quoted)
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(character);
            }
        }

        if (quoted)
            throw new ArgumentException("ADB command contains unmatched quotes.", nameof(commandLine));
        if (current.Length > 0)
            result.Add(current.ToString());

        return result;
    }


    public async Task<WatchDeviceInfo?> GetConnectedWatchInfoAsync(CancellationToken token = default)
    {
        var devices = await RunAsync(new[] { "devices", "-l" }, token);
        var line = devices.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => value.Trim())
            .FirstOrDefault(value => (value.EndsWith(" device", StringComparison.Ordinal)
                || value.Contains(" device ", StringComparison.Ordinal))
                && !value.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase));
        if (line is null) return null;

        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var serial = parts[0];
        var properties = parts.Skip(1).Select(part => part.Split(':', 2))
            .Where(pair => pair.Length == 2).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.OrdinalIgnoreCase);
        var model = properties.GetValueOrDefault("model")?.Replace('_', ' ') ?? string.Empty;
        var device = properties.GetValueOrDefault("device") ?? string.Empty;
        var manufacturer = properties.GetValueOrDefault("manufacturer") ?? string.Empty;

        if (string.IsNullOrWhiteSpace(model))
            model = (await RunAsync(new[] { "-s", serial, "shell", "getprop", "ro.product.model" }, token)).Trim();
        if (string.IsNullOrWhiteSpace(device))
            device = (await RunAsync(new[] { "-s", serial, "shell", "getprop", "ro.product.device" }, token)).Trim();
        if (string.IsNullOrWhiteSpace(manufacturer))
            manufacturer = (await RunAsync(new[] { "-s", serial, "shell", "getprop", "ro.product.manufacturer" }, token)).Trim();

        return new WatchDeviceInfo(serial, string.IsNullOrWhiteSpace(model) ? "Unknown Android device" : model,
            device, manufacturer);
    }

    public async Task<string> GetMdnsServicesAsync(CancellationToken token = default)
    {
        await RunAsync(new[] { "start-server" }, token);
        return await RunAsync(new[] { "mdns", "services" }, token);
    }

    public static IReadOnlyList<string> ParseMdnsEndpoints(string services, string serviceType) =>
        services.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Contains(serviceType, StringComparison.Ordinal))
            .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LastOrDefault())
            .Where(endpoint => !string.IsNullOrWhiteSpace(endpoint) && endpoint.Contains(':'))
            .Select(endpoint => endpoint!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public async Task PairAsync(string pairingEndpoint, string pairingCode, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(pairingEndpoint) || !pairingEndpoint.Contains(':'))
            throw new ArgumentException("Enter a valid pairing address in IP:port format.", nameof(pairingEndpoint));
        if (pairingCode.Length != 6 || pairingCode.Any(character => !char.IsDigit(character)))
            throw new ArgumentException("The pairing code must contain exactly six digits.", nameof(pairingCode));

        var output = await RunAsync(new[] { "pair", pairingEndpoint.Trim(), pairingCode }, token);
        if (!output.Contains("Successfully paired", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"ADB did not confirm pairing. {output.Trim()}");
    }

    public async Task ConnectAsync(string connectEndpoint, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(connectEndpoint) || !connectEndpoint.Contains(':'))
            throw new ArgumentException("Enter a valid debugging address in IP:port format.", nameof(connectEndpoint));
        await RunAsync(new[] { "connect", connectEndpoint.Trim() }, token);
    }

    public async Task<string> DiscoverAsync(CancellationToken token = default)
    {
        var services = await GetMdnsServicesAsync(token);
        var endpoints = ParseMdnsEndpoints(services, "_adb-tls-connect._tcp");
        if (endpoints.Count == 1)
            await ConnectAsync(endpoints[0], token);
        else if (endpoints.Count > 1)
            throw new InvalidOperationException("Multiple wireless debugging endpoints were found. Pair or connect to the intended watch manually.");

        var devices = await RunAsync(new[] { "devices", "-l" }, token);
        return $"mDNS services:\n{services}\nADB devices:\n{devices}";
    }

    private async Task<string> GetConnectedSerialAsync(CancellationToken token)
    {
        var devices = await RunAsync(new[] { "devices" }, token);
        var serial = devices
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.EndsWith("\tdevice", StringComparison.Ordinal)
                || line.EndsWith(" device", StringComparison.Ordinal));

        if (serial is null)
            throw new InvalidOperationException(
                "No authorized ADB device is connected. Enable Wireless debugging and pair/connect the watch first.");

        return serial.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
    }

    public async Task<string> ListWatchFilesAsync(string watchPath, CancellationToken token = default)
    {
        var device = await GetConnectedSerialAsync(token);
        var normalizedPath = watchPath.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(normalizedPath))
            throw new ArgumentException("The watch destination folder is empty.", nameof(watchPath));

        // A first sync may target a folder that does not exist on the watch yet.
        // Create it before running find; Android find returns a non-zero exit code
        // for a missing root, which previously prevented both sync workflows.
        await RunAsync(new[] { "-s", device, "shell", "mkdir", "-p", ShellQuote(normalizedPath) }, token);
        return await RunAsync(
            new[] { "-s", device, "shell", "find", ShellQuote(normalizedPath), "-type", "f" }, token);
    }

    public async Task DeleteRemoteFileAsync(string remotePath, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(remotePath) || !remotePath.StartsWith("/", StringComparison.Ordinal))
            throw new ArgumentException("The watch file path must be an absolute path.", nameof(remotePath));

        var device = await GetConnectedSerialAsync(token);
        var quotedPath = ShellQuote(remotePath);

        // Quote the complete remote path inside the device-side shell command.
        // This is required for legacy folders such as "YouTube playlist".
        await RunAsync(new[] { "-s", device, "shell", $"rm -f -- {quotedPath}" }, token);

        // Verify independently using the same fully quoted path.
        try
        {
            await RunAsync(new[] { "-s", device, "shell", $"test ! -e {quotedPath} && test ! -L {quotedPath}" }, token);
        }
        catch (InvalidOperationException ex)
        {
            throw new IOException(
                $"ADB ran the delete command, but the file still exists on the watch: '{remotePath}'. {ex.Message}", ex);
        }
    }
    public async Task PushFileAsync(string localPath, string remotePath, CancellationToken token = default)
    {
        if (!File.Exists(localPath))
            throw new FileNotFoundException("Local podcast file was not found.", localPath);

        var device = await GetConnectedSerialAsync(token);
        var remoteDirectory = remotePath[..remotePath.LastIndexOf('/')];
        await RunAsync(new[] { "-s", device, "shell", "mkdir", "-p", ShellQuote(remoteDirectory) }, token);
        await RunAsync(new[] { "-s", device, "push", localPath, remotePath }, token);

        var remoteSizeText = await RunAsync(new[] { "-s", device, "shell", "stat", "-c", "%s", ShellQuote(remotePath) }, token);
        if (!long.TryParse(remoteSizeText.Trim(), out var remoteSize))
            throw new IOException($"Could not verify the transferred file on the watch: {remotePath}");

        var localSize = new FileInfo(localPath).Length;
        if (remoteSize != localSize)
            throw new IOException($"Transfer verification failed for {Path.GetFileName(localPath)}. PC: {localSize} bytes; watch: {remoteSize} bytes.");
    }
}
