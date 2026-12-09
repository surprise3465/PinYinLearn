using System.Diagnostics;
using System.IO;
using System.Net.Http;

namespace PinYinLearn.Parent.Services;

/// <summary>
/// 家长端启动时拉起本机素材服务；服务端只作为后台 API，不再需要单独开浏览器。
/// </summary>
public static class ServerLauncher
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private static Process? _process;

    public static async Task<bool> IsRunningAsync(string serverUrl)
    {
        try
        {
            using var response = await Http.GetAsync($"{serverUrl.TrimEnd('/')}/api/health");
            return response.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static async Task<bool> EnsureRunningAsync(string serverUrl)
    {
        if (await IsRunningAsync(serverUrl))
        {
            return true;
        }

        if (_process is { HasExited: false })
        {
            return await WaitUntilReadyAsync(serverUrl);
        }

        var project = FindServerProject();
        if (project is null)
        {
            return false;
        }

        var exe = Path.Combine(project, "bin", "Debug", "net8.0", "PinYinLearn.Server.exe");
        var startInfo = File.Exists(exe)
            ? new ProcessStartInfo { FileName = exe, WorkingDirectory = Path.GetDirectoryName(exe)! }
            : new ProcessStartInfo
            {
                FileName = "dotnet",
                WorkingDirectory = Path.GetDirectoryName(Path.GetDirectoryName(project))!,
                Arguments = $"run --project \"{project}\" --no-build"
            };

        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.WindowStyle = ProcessWindowStyle.Hidden;

        try
        {
            _process = Process.Start(startInfo);
        }
        catch (Exception)
        {
            return false;
        }

        return await WaitUntilReadyAsync(serverUrl);
    }

    private static async Task<bool> WaitUntilReadyAsync(string serverUrl)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            if (await IsRunningAsync(serverUrl))
            {
                return true;
            }
            await Task.Delay(300);
        }
        return false;
    }

    private static string? FindServerProject()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && directory is not null; i++)
        {
            var candidate = Path.Combine(
                directory.FullName,
                "src",
                "PinYinLearn.Server",
                "PinYinLearn.Server.csproj");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            directory = directory.Parent;
        }

        return null;
    }
}
