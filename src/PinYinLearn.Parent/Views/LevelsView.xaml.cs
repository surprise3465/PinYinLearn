using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using PinYinLearn.Shared.Models;
using PinYinLearn.Shared.Services;

namespace PinYinLearn.Parent.Views;

public partial class LevelsView : UserControl
{
    private readonly LoadedPack _pack;
    private readonly ProgressService _progress;
    private readonly Action<string> _switchLevel;

    public LevelsView(LoadedPack pack, ProgressService progress, Action<string> switchLevel)
    {
        InitializeComponent();
        _pack = pack;
        _progress = progress;
        _switchLevel = switchLevel;

        PackText.Text = $"{pack.Manifest.Name} · 版本 {pack.Manifest.Version} · {pack.Manifest.Levels.Count} 关";
        StarsText.Text = _progress.GetStars().ToString();
        LevelsList.ItemsSource = _progress.GetLevelOverviews(pack.Manifest.Levels);
    }

    private void SwitchLevel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string levelId } && !string.IsNullOrWhiteSpace(levelId))
        {
            _switchLevel(levelId);
        }
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            "确定重置本关的学习记录？字词内容不会删除。",
            "家长确认",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        _progress.ResetProgress();
        StarsText.Text = _progress.GetStars().ToString();
        LevelsList.ItemsSource = _progress.GetLevelOverviews(_pack.Manifest.Levels);
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var directory = Path.Combine(_pack.RootPath, "levels");
        if (!Directory.Exists(directory))
        {
            directory = _pack.RootPath;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = directory,
            UseShellExecute = true
        });
    }
}
