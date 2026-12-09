using System.IO;
using System.Windows;
using PinYinLearn.Parent.Services;
using PinYinLearn.Shared.Services;

namespace PinYinLearn.Parent;

public partial class App : Application
{
    private AudioService? _audioService;
    private PackService? _packService;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            _packService = new PackService();
            var loadedPack = _packService.LoadLocalPack();

            _audioService = new AudioService();
            var window = new MainWindow(loadedPack, _packService, _audioService);
            MainWindow = window;
            window.Show();

            // 服务端只做后台静默同步，不阻塞离线启动。
            _ = _packService.SyncAsync();
        }
        catch (Exception ex)
        {
            var logDirectory = Path.Combine(AppContext.BaseDirectory, "Data");
            Directory.CreateDirectory(logDirectory);
            File.WriteAllText(Path.Combine(logDirectory, "startup-error.txt"), ex.ToString());

            MessageBox.Show(
                $"拼音桥启动失败：\n{ex.Message}",
                "启动失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _audioService?.Dispose();
        _packService?.Dispose();
        base.OnExit(e);
    }
}
