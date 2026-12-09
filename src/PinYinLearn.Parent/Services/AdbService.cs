using System.Diagnostics;
using System.IO;
using System.Text;

namespace PinYinLearn.Parent.Services;

public sealed record AdbDevice(string Serial, string State, string Model)
{
    public string Display => State == "device"
        ? $"{Model}（{Serial}）"
        : $"{Serial} · {State}";
}

public sealed record AdbResult(bool Success, string Output, string Error)
{
    public string Summary => Success
        ? (string.IsNullOrWhiteSpace(Output) ? "完成" : Output.Trim())
        : (string.IsNullOrWhiteSpace(Error) ? Output.Trim() : Error.Trim());
}

public sealed class AdbService
{
    public const string ChildPackage = "com.pinyinbridge.child";

    public AdbService()
    {
        AdbPath = ResolveAdbPath();
    }

    public string AdbPath { get; }

    public bool IsAvailable => !string.IsNullOrWhiteSpace(AdbPath) && File.Exists(AdbPath);

    public async Task<IReadOnlyList<AdbDevice>> GetDevicesAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(new[] { "devices", "-l" }, cancellationToken);
        var devices = new List<AdbDevice>();
        foreach (var line in result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var text = line.Trim();
            if (text.Length == 0
                || text.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith('*'))
            {
                continue;
            }

            // 新版 adb 用空格分隔，旧版用制表符；统一按空白拆分。
            var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            var serial = parts[0];
            var state = parts[1];
            var model = parts.FirstOrDefault(part => part.StartsWith("model:", StringComparison.Ordinal))?[6..]
                        ?? serial;
            devices.Add(new AdbDevice(serial, state, model));
        }

        return devices;
    }

    public Task<AdbResult> InstallAsync(string serial, string apkPath, CancellationToken cancellationToken = default)
    {
        return RunAsync(new[] { "-s", serial, "install", "-r", apkPath }, cancellationToken, TimeSpan.FromMinutes(5));
    }

    public Task<AdbResult> ReverseAsync(string serial, int port, CancellationToken cancellationToken = default)
    {
        return RunAsync(
            new[] { "-s", serial, "reverse", $"tcp:{port}", $"tcp:{port}" },
            cancellationToken);
    }

    public Task<AdbResult> LaunchAsync(string serial, CancellationToken cancellationToken = default)
    {
        return RunAsync(
            new[] { "-s", serial, "shell", "monkey", "-p", ChildPackage, "-c", "android.intent.category.LAUNCHER", "1" },
            cancellationToken);
    }

    public Task<AdbResult> UninstallAsync(string serial, CancellationToken cancellationToken = default)
    {
        return RunAsync(new[] { "-s", serial, "uninstall", ChildPackage }, cancellationToken);
    }

    public async Task<AdbResult> RunAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        if (!IsAvailable)
        {
            return new AdbResult(false, string.Empty, "没有找到 adb。请安装 Android platform-tools，或在设置中指定 adb 路径。");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = AdbPath,
            WorkingDirectory = Path.GetDirectoryName(AdbPath)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            return new AdbResult(false, string.Empty, "adb 命令超时。");
        }

        var output = await outputTask;
        var error = await errorTask;
        return new AdbResult(process.ExitCode == 0, output, error);
    }

    private static string ResolveAdbPath()
    {
        var configured = Environment.GetEnvironmentVariable("ADB_PATH");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        var configFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".pinyinlearn",
            "adb_path.txt");
        if (File.Exists(configFile))
        {
            var path = File.ReadAllText(configFile).Trim();
            if (File.Exists(path))
            {
                return path;
            }
        }

        string[] candidates =
        {
            @"D:\Android\android-sdk\platform-tools\adb.exe",
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Android", "Sdk", "platform-tools", "adb.exe")
        };
        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var pathVariable = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory.Trim(), "adb.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return string.Empty;
    }
}
