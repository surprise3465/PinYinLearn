using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MaterialDesignThemes.Wpf;
using PinYinLearn.Parent.Services;
using PinYinLearn.Shared.Services;

namespace PinYinLearn.Parent.ViewModels;

public partial class LevelJourneyViewModel : ObservableObject
{
    public ObservableCollection<JourneyStageViewModel> Stages { get; } = new();

    [ObservableProperty]
    private int completedActivities;

    [ObservableProperty]
    private int totalActivities;

    [ObservableProperty]
    private double percent;

    [ObservableProperty]
    private int stars;

    [ObservableProperty]
    private bool isLevelComplete;

    [ObservableProperty]
    private string medalText = string.Empty;

    public void Update(
        int cardCount,
        IReadOnlyDictionary<string, int> completedCounts,
        int stars,
        int currentStageIndex)
    {
        var totalPerStage = Math.Max(0, cardCount);
        Stages.Clear();
        Stages.Add(CreateStage(
            "识字", "看字选拼音", PackIconKind.FormatLetterCase,
            completedCounts.GetValueOrDefault(ProgressService.ActivityCharQuiz),
            totalPerStage, currentStageIndex == 0));
        Stages.Add(CreateStage(
            "识拼音", "看拼音选字", PackIconKind.Translate,
            completedCounts.GetValueOrDefault(ProgressService.ActivityPinyinQuiz),
            totalPerStage, currentStageIndex == 1));
        Stages.Add(CreateStage(
            "跟读", "读一读", PackIconKind.Microphone,
            completedCounts.GetValueOrDefault(ProgressService.ActivityRead),
            totalPerStage, currentStageIndex == 2));

        CompletedActivities = Stages.Sum(stage => stage.Completed);
        TotalActivities = Stages.Sum(stage => stage.Total);
        Percent = TotalActivities == 0 ? 0 : CompletedActivities * 100.0 / TotalActivities;
        Stars = stars;
        IsLevelComplete = TotalActivities > 0 && CompletedActivities >= TotalActivities;
        MedalText = IsLevelComplete
            ? "本关勋章已获得"
            : $"再完成 {Math.Max(0, TotalActivities - CompletedActivities)} 个活动获得勋章";
    }

    private static JourneyStageViewModel CreateStage(
        string title,
        string subtitle,
        PackIconKind icon,
        int completed,
        int total,
        bool isCurrent)
    {
        var safeTotal = Math.Max(0, total);
        var safeCompleted = Math.Clamp(completed, 0, safeTotal);
        return new JourneyStageViewModel
        {
            Title = title,
            Subtitle = subtitle,
            Icon = icon,
            Completed = safeCompleted,
            Total = safeTotal,
            Percent = safeTotal == 0 ? 0 : safeCompleted * 100.0 / safeTotal,
            IsCurrent = isCurrent,
            IsComplete = safeTotal > 0 && safeCompleted >= safeTotal
        };
    }
}

public sealed class JourneyStageViewModel
{
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public PackIconKind Icon { get; init; }
    public int Completed { get; init; }
    public int Total { get; init; }
    public double Percent { get; init; }
    public bool IsCurrent { get; init; }
    public bool IsComplete { get; init; }
    public string CountText => $"{Completed} / {Total}";
    public string StatusText => IsComplete ? "已完成" : Completed > 0 ? "进行中" : "未开始";
}
