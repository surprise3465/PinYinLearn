using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using PinYinLearn.Parent.Services;
using PinYinLearn.Shared.Models;
using PinYinLearn.Shared.Services;

namespace PinYinLearn.Parent.Views;

public partial class SettingsView : UserControl
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly LoadedPack _pack;
    private readonly PackService _packService;
    private readonly string _serverUrl;
    private bool _initialized;

    public SettingsView(LoadedPack pack, PackService packService)
    {
        InitializeComponent();
        _pack = pack;
        _packService = packService;
        _serverUrl = packService.ServerUrl.TrimEnd('/');

        ServerUrlText.Text = _serverUrl;
        PackText.Text = $"{pack.Manifest.Name} · 版本 {pack.Manifest.Version} · {pack.Manifest.Levels.Count} 关";
        SyncStatusText.Text = _packService.SyncStatus;
        AiKeyText.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".pinyinlearn",
            "deepseek_api_key.txt");

        var adb = new AdbService();
        AdbText.Text = adb.IsAvailable ? adb.AdbPath : "未找到 adb";
        var apk = FindApk();
        ApkText.Text = apk ?? "尚未构建（src/PinYinLearn.Child/bin/Debug/net9.0-android）";

        _packService.SyncStatusChanged += OnSyncStatusChanged;
        Unloaded += (_, _) => _packService.SyncStatusChanged -= OnSyncStatusChanged;

        Loaded += async (_, _) =>
        {
            if (_initialized) return;
            _initialized = true;
            await RefreshStatusAsync();
        };
    }

    private void OnSyncStatusChanged(object? sender, EventArgs e)
    {
        Dispatcher.Invoke(() => SyncStatusText.Text = _packService.SyncStatus);
    }

    private async Task RefreshStatusAsync()
    {
        ServerStatusText.Text = await ServerLauncher.IsRunningAsync(_serverUrl)
            ? "运行中"
            : "未运行";

        try
        {
            using var response = await Http.GetAsync($"{_serverUrl}/api/studio/config");
            if (!response.IsSuccessStatusCode)
            {
                AiStatusText.Text = "服务未运行，无法读取";
                return;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            var ai = root.TryGetProperty("aiConfigured", out var aiElement) && aiElement.GetBoolean();
            var mock = root.TryGetProperty("mock", out var mockElement) && mockElement.GetBoolean();
            AiStatusText.Text = mock ? "演示模式" : ai ? "DeepSeek 已连接" : "未配置";
        }
        catch (Exception)
        {
            AiStatusText.Text = "服务未运行，无法读取";
        }
    }

    private async void StartServer_Click(object sender, RoutedEventArgs e)
    {
        ServerStatusText.Text = "正在启动……";
        var started = await ServerLauncher.EnsureRunningAsync(_serverUrl);
        ServerStatusText.Text = started ? "运行中" : "启动失败";
        await RefreshStatusAsync();
    }

    private async void OpenStudio_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = $"{_serverUrl}/studio",
            UseShellExecute = true
        });
    }

    private async void CheckPackUpdate_Click(object sender, RoutedEventArgs e)
    {
        SyncUpdateButton.IsEnabled = false;
        SyncStatusText.Text = "正在检查更新……";
        try
        {
            await _packService.SyncAsync();
            SyncStatusText.Text = _packService.SyncStatus;
        }
        finally
        {
            SyncUpdateButton.IsEnabled = true;
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        Application.Current.Shutdown();
    }

    private static string? FindApk()
    {
        string[] relativePaths =
        {
            Path.Combine("bin", "Release", "net9.0-android", "publish", "com.pinyinbridge.child-Signed.apk"),
            Path.Combine("bin", "Release", "net9.0-android", "com.pinyinbridge.child-Signed.apk"),
            Path.Combine("bin", "Debug", "net9.0-android", "com.pinyinbridge.child-Signed.apk")
        };

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && directory is not null; i++)
        {
            foreach (var relativePath in relativePaths)
            {
                var candidate = Path.Combine(
                    directory.FullName,
                    "src",
                    "PinYinLearn.Child",
                    relativePath);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            directory = directory.Parent;
        }

        return null;
    }
}
