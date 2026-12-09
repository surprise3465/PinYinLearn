using System.Windows;
using System.Windows.Controls;
using PinYinLearn.Shared.Models;
using PinYinLearn.Parent.Services;
using PinYinLearn.Parent.ViewModels;
using PinYinLearn.Parent.Views;
using PinYinLearn.Shared.Services;

namespace PinYinLearn.Parent;

public partial class MainWindow : Window
{
    private readonly LoadedPack _pack;
    private readonly PackService _packService;
    private readonly AudioService _audio;
    private readonly ContentService _contentService = new();
    private readonly ChildProgressService _childProgress;
    private ProgressService? _progressService;
    private MainViewModel? _viewModel;

    private LevelsView? _levelsView;
    private StudioView? _studioView;
    private DevicesView? _devicesView;
    private SettingsView? _settingsView;
    private ProgressService? _levelsProgress;

    public MainWindow(LoadedPack pack, PackService packService, AudioService audio)
    {
        InitializeComponent();
        WindowStyle = WindowStyle.None;
        WindowState = WindowState.Maximized;
        _pack = pack;
        _packService = packService;
        _audio = audio;
        Title = $"拼音桥 · {pack.Manifest.Name}";
        _childProgress = new ChildProgressService(packService.ServerUrl);
        LoadLevel(pack.LevelId);
        UpdateNavState("preview");
        Closed += (_, _) =>
        {
            _progressService?.Dispose();
            _childProgress.Dispose();
        };
        Loaded += OnFirstLoaded;
    }

    private async void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        try
        {
            // 服务端只作为后台 API，静默拉起，失败也不影响离线学习预览。
            await ServerLauncher.EnsureRunningAsync(_packService.ServerUrl);
        }
        catch (Exception)
        {
            // 忽略：设置页会显示服务状态，用户可手动重试。
        }
    }

    private void LoadLevel(string levelId)
    {
        if (_viewModel is not null && _viewModel.LevelId == levelId)
        {
            return;
        }

        var level = _contentService.LoadLevel(_pack, levelId);
        var progress = new ProgressService(_pack.Manifest.PackId, levelId);
        var viewModel = new MainViewModel(level, progress, _audio);

        var previousProgress = _progressService;
        _progressService = progress;
        _viewModel = viewModel;
        DataContext = viewModel;
        previousProgress?.Dispose();
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag })
        {
            Activate(tag);
        }
    }

    private void Activate(string tag)
    {
        var isPreview = tag == "preview";
        LearningRoot.Visibility = isPreview ? Visibility.Visible : Visibility.Collapsed;
        ModuleHost.Visibility = isPreview ? Visibility.Collapsed : Visibility.Visible;

        if (!isPreview)
        {
            ModuleHost.Content = tag switch
            {
                "levels" => GetLevelsView(),
                "studio" => _studioView ??= new StudioView(_packService.ServerUrl),
                "devices" => _devicesView ??= new DevicesView(_childProgress),
                "settings" => _settingsView ??= new SettingsView(_pack, _packService),
                _ => ModuleHost.Content
            };
        }

        UpdateNavState(tag);
    }

    private LevelsView GetLevelsView()
    {
        if (_viewModel is null)
        {
            throw new InvalidOperationException("学习内容尚未加载。");
        }

        if (_levelsView is null || !ReferenceEquals(_levelsProgress, _viewModel.Progress))
        {
            _levelsProgress = _viewModel.Progress;
            _levelsView = new LevelsView(_pack, _viewModel.Progress, SwitchLevel);
        }

        return _levelsView;
    }

    private void SwitchLevel(string levelId)
    {
        LoadLevel(levelId);
        _levelsView = null;
        Activate("preview");
    }

    private void UpdateNavState(string tag)
    {
        ResetNavButton(NavPreview);
        ResetNavButton(NavLevels);
        ResetNavButton(NavStudio);
        ResetNavButton(NavDevices);
        ResetNavButton(NavSettings);

        var active = tag switch
        {
            "levels" => NavLevels,
            "studio" => NavStudio,
            "devices" => NavDevices,
            "settings" => NavSettings,
            _ => NavPreview
        };

        active.Background = new System.Windows.Media.SolidColorBrush(
            System.Windows.Media.Color.FromRgb(0xE6, 0xF4, 0xF1));
        active.Foreground = new System.Windows.Media.SolidColorBrush(
            System.Windows.Media.Color.FromRgb(0x0F, 0x76, 0x6E));
    }

    private static void ResetNavButton(Button button)
    {
        button.ClearValue(Control.BackgroundProperty);
        button.ClearValue(Control.ForegroundProperty);
    }

    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
