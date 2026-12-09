using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PinYinLearn.Parent.Services;

namespace PinYinLearn.Parent.Views;

public partial class DevicesView : UserControl
{
    private readonly AdbService _adb = new();
    private readonly ChildProgressService _progressService;
    private bool _initialized;

    public DevicesView(ChildProgressService progressService)
    {
        InitializeComponent();
        _progressService = progressService;
        AdbStatusText.Text = _adb.IsAvailable
            ? $"adb 已就绪：{_adb.AdbPath}"
            : "没有找到 adb。请安装 Android platform-tools，或设置 ADB_PATH。";

        var apk = FindBuiltApk();
        if (apk is not null)
        {
            ApkPathBox.Text = apk;
        }

        Loaded += async (_, _) =>
        {
            if (_initialized) return;
            _initialized = true;
            await RefreshDevicesAsync();
            await RefreshProgressAsync();
        };
    }

    private AdbDevice? SelectedDevice =>
        DeviceCombo.SelectedItem as AdbDevice
        ?? (DeviceCombo.Items.Count > 0 ? DeviceCombo.Items[0] as AdbDevice : null);

    private async Task RefreshDevicesAsync()
    {
        if (!_adb.IsAvailable)
        {
            Log("adb 不可用，跳过设备扫描。");
            return;
        }

        var devices = await _adb.GetDevicesAsync();
        DeviceCombo.ItemsSource = devices;
        if (devices.Count > 0)
        {
            DeviceCombo.SelectedIndex = 0;
            Log($"发现 {devices.Count} 台设备。");
        }
        else
        {
            Log("没有发现设备。请检查 USB 调试是否已授权。");
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshDevicesAsync();
        await RefreshProgressAsync();
    }

    private async void RefreshProgress_Click(object sender, RoutedEventArgs e)
    {
        await RefreshProgressAsync();
    }

    private async Task RefreshProgressAsync()
    {
        try
        {
            var devices = await _progressService.GetDevicesAsync();
            ProgressList.ItemsSource = devices;
            ProgressEmptyText.Text = "暂无上报。让孩子先在平板上学一会儿。";
            ProgressEmptyText.Visibility = devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Log($"学情：读取到 {devices.Count} 台设备的上报。");
        }
        catch (Exception error)
        {
            ProgressList.ItemsSource = Array.Empty<ChildDeviceProgress>();
            ProgressEmptyText.Text = $"读不到学情：{error.Message}";
            ProgressEmptyText.Visibility = Visibility.Visible;
            Log("学情读取失败，服务端可能还没启动。");
        }
    }

    private void BrowseApk_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择儿童端 APK",
            Filter = "Android 安装包 (*.apk)|*.apk",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() == true)
        {
            ApkPathBox.Text = dialog.FileName;
        }
    }

    private async void InstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedDevice is not { } device)
        {
            Log("没有可用的平板。");
            return;
        }

        var apk = ApkPathBox.Text.Trim();
        if (!File.Exists(apk))
        {
            Log("APK 不存在。请先构建儿童端，或手动选择 APK。");
            return;
        }

        Log($"开始安装到 {device.Serial}……");
        var result = await _adb.InstallAsync(device.Serial, apk);
        Log(result.Summary);
    }

    private async void TunnelButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedDevice is not { } device)
        {
            Log("没有可用的平板。");
            return;
        }

        var result = await _adb.ReverseAsync(device.Serial, 5088);
        Log(result.Success
            ? "隧道已打开：平板内的 127.0.0.1:5088 指向本机家长端。"
            : result.Summary);
    }

    private async void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedDevice is not { } device)
        {
            Log("没有可用的平板。");
            return;
        }

        var result = await _adb.LaunchAsync(device.Serial);
        Log(result.Success ? "已请求启动儿童端。" : result.Summary);
    }

    private async void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedDevice is not { } device)
        {
            Log("没有可用的平板。");
            return;
        }

        var confirm = MessageBox.Show(
            "确定从平板上卸载儿童端？",
            "确认卸载",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var result = await _adb.UninstallAsync(device.Serial);
        Log(result.Success ? "已卸载儿童端。" : result.Summary);
    }

    private void Log(string message)
    {
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogBox.ScrollToEnd();
    }

    private static string? FindBuiltApk()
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
