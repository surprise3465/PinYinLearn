using Microsoft.Maui.Controls.Shapes;
using PinYinLearn.Child.Services;
using PinYinLearn.Child.ViewModels;
using PinYinLearn.Shared.Models;
using PinYinLearn.Shared.Services;

namespace PinYinLearn.Child;

public partial class MainPage : ContentPage
{
    private const string LevelPreferenceKey = "level-id";

    private readonly AndroidAudioPlayer _audio = new();
    private readonly ProgressSyncService _sync = new();
    private readonly ContentService _contentService = new();
    private PackService? _packService;
    private LoadedPack? _pack;
    private ProgressService? _progress;
    private ChildMainViewModel? _viewModel;
    private bool _loaded;

    public MainPage()
    {
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            StatusLabel.Text = "正在准备今天的拼音故事……";
            await ChildRuntime.EnsureBundledPacksAsync();

            _packService = new PackService(ChildRuntime.CreatePackEnvironment());
            _pack = _packService.LoadLocalPack();

            var savedLevelId = Preferences.Default.Get(LevelPreferenceKey, string.Empty);
            var levelId = _pack.Manifest.Levels.Any(level => level.LevelId == savedLevelId)
                ? savedLevelId
                : _pack.LevelId;
            LoadLevel(levelId);

            LoadingPanel.IsVisible = false;
            ContentRoot.IsVisible = true;

            _ = SyncAsync();
        }
        catch (Exception error)
        {
            LoadingPanel.IsVisible = false;
            StatusLabel.Text = $"还没有拿到素材包。\n请让家长在电脑上打开家长端，并通过 ADB 连接平板。\n\n{error.Message}";
            StatusLabel.TextColor = Color.FromArgb("#B91C1C");
            StatusLabel.IsVisible = true;
        }
    }

    private void LoadLevel(string levelId)
    {
        if (_pack is null)
        {
            return;
        }

        var ordered = _pack.Manifest.Levels.OrderBy(level => level.Order).ToList();
        if (ordered.Count == 0)
        {
            return;
        }

        var level = ordered.FirstOrDefault(item => item.LevelId == levelId) ?? ordered[0];
        var content = _contentService.LoadLevel(_pack, level.LevelId);

        _progress?.Dispose();
        _progress = new ProgressService(_pack.Manifest.PackId, level.LevelId, ChildRuntime.DatabasePath);

        _viewModel = new ChildMainViewModel(content, _progress, _audio);
        _viewModel.ProgressChanged += snapshot => _ = _sync.PushAsync(snapshot);

        var index = ordered.FindIndex(item => item.LevelId == level.LevelId);
        var next = index >= 0 && index + 1 < ordered.Count ? ordered[index + 1] : null;
        _viewModel.SetNextLevel(next?.LevelId, next?.Title ?? string.Empty);
        RefreshLevelGrid();

        BindingContext = _viewModel;
        Preferences.Default.Set(LevelPreferenceKey, level.LevelId);
        LevelButton.Text = $"第 {level.Order} / {ordered.Count} 关";
        LevelPicker.IsVisible = false;
    }

    private async Task SyncAsync()
    {
        if (_packService is null)
        {
            return;
        }

        try
        {
            await _packService.SyncAsync();
            if (_viewModel is not null)
            {
                _viewModel.SyncMessage = _packService.SyncStatus;
            }
        }
        catch (Exception)
        {
            // 离线时保持本地素材包。
        }
    }

    private void LevelPicker_Click(object sender, EventArgs e)
    {
        if (_pack is null || _progress is null || _viewModel is null)
        {
            return;
        }

        // 每次打开都重新算一遍，保证星星和进度是最新的。
        RefreshLevelGrid();
        LevelPicker.IsVisible = true;
    }

    private void CloseLevelPicker_Click(object sender, EventArgs e)
    {
        LevelPicker.IsVisible = false;
    }

    private void RefreshLevelGrid()
    {
        if (_pack is null || _progress is null)
        {
            return;
        }

        var options = _progress.GetLevelOverviews(_pack.Manifest.Levels);
        LevelGrid.Children.Clear();
        for (var index = 0; index < options.Count; index++)
        {
            var card = BuildLevelCard(options[index]);
            Grid.SetColumn(card, index % 5);
            Grid.SetRow(card, index / 5);
            LevelGrid.Children.Add(card);
        }

        LevelCountText.Text = $"共 {options.Count} 关";
    }

    private View BuildLevelCard(LevelOverview option)
    {
        var meta = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        meta.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        meta.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

        var status = new Label
        {
            Text = option.StatusText,
            FontSize = 14,
            TextColor = Color.FromArgb("#0F766E")
        };
        var stars = new HorizontalStackLayout
        {
            Spacing = 3,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center
        };
        stars.Children.Add(new Image
        {
            Source = "icon_star.png",
            WidthRequest = 15,
            HeightRequest = 15,
            VerticalOptions = LayoutOptions.Center
        });
        stars.Children.Add(new Label
        {
            Text = option.Stars.ToString(),
            FontSize = 15,
            FontAttributes = FontAttributes.Bold,
            TextColor = Color.FromArgb("#D97706"),
            VerticalOptions = LayoutOptions.Center
        });
        meta.Children.Add(status);
        meta.Children.Add(stars);
        Grid.SetColumn(stars, 1);

        var content = new VerticalStackLayout
        {
            Spacing = 2,
            Children =
            {
                new Label
                {
                    Text = option.Title,
                    FontSize = 16,
                    FontAttributes = FontAttributes.Bold,
                    TextColor = Color.FromArgb("#24302D"),
                    MaxLines = 2,
                    LineBreakMode = LineBreakMode.WordWrap
                },
                new Label
                {
                    Text = option.Subtitle,
                    FontSize = 12,
                    TextColor = Color.FromArgb("#6B7280"),
                    MaxLines = 1,
                    LineBreakMode = LineBreakMode.TailTruncation
                },
                meta,
                new ProgressBar
                {
                    Progress = Math.Clamp(option.ProgressPercent / 100.0, 0, 1),
                    ProgressColor = Color.FromArgb("#0F766E"),
                    HeightRequest = 8
                }
            }
        };

        var card = new Border
        {
            BackgroundColor = Color.FromArgb(option.IsCurrent ? "#E6F4F1" : "#FFFEFA"),
            Stroke = Color.FromArgb(option.IsCurrent ? "#0F766E" : "#D8D2C4"),
            StrokeThickness = option.IsCurrent ? 4 : 2,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(12, 10),
            Content = content
        };

        var tap = new TapGestureRecognizer { CommandParameter = option };
        tap.Tapped += (_, args) =>
        {
            if (args.Parameter is LevelOverview selected)
            {
                LoadLevel(selected.LevelId);
            }
        };
        card.GestureRecognizers.Add(tap);
        return card;
    }

    private void NextLevel_Click(object sender, EventArgs e)
    {
        if (_viewModel?.HasNextLevel == true && _viewModel.NextLevelId is { Length: > 0 } nextLevelId)
        {
            LoadLevel(nextLevelId);
            return;
        }

        LevelPicker_Click(sender, e);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _audio.Dispose();
        _progress?.Dispose();
    }

    private async void ResetLevel_Click(object sender, EventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        var confirmed = await DisplayAlert(
            "重置本关",
            "会清除本关的星星和全部答题、跟读记录，确定重置吗？",
            "重置",
            "取消");
        if (!confirmed)
        {
            return;
        }

        _viewModel.ResetLevelProgress();
    }
}
