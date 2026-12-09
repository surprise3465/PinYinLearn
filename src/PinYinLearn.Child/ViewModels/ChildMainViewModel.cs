using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using PinYinLearn.Child.Services;
using PinYinLearn.Shared.Models;
using PinYinLearn.Shared.Services;

namespace PinYinLearn.Child.ViewModels;

public partial class ChildMainViewModel : ObservableObject
{
    private readonly LevelContent _level;
    private readonly ProgressService _progress;
    private readonly IAudioPlayer _audio;
    private readonly Random _random = new();
    private WordCard? _lastCharQuizCard;
    private WordCard? _lastPinyinQuizCard;
    private WordCard? _lastReadCard;
    private bool _suppressTabSave = true;

    public ObservableCollection<WordCard> Cards { get; }
    public ObservableCollection<IntroSentence> IntroSentences { get; }
    public ObservableCollection<QuizOption> CharQuizOptions { get; } = new();
    public ObservableCollection<QuizOption> PinyinQuizOptions { get; } = new();

    public string[] TabTitles { get; } = { "故事", "字词卡", "选拼音", "选字", "读一读" };

    [ObservableProperty]
    private int selectedTabIndex;

    [ObservableProperty]
    private string levelTitle = string.Empty;

    [ObservableProperty]
    private string levelSubtitle = string.Empty;

    [ObservableProperty]
    private string introFullText = string.Empty;

    [ObservableProperty]
    private FormattedString introFormattedText = new();

    [ObservableProperty]
    private IReadOnlyList<PinyinToken> charQuizWordTokens = Array.Empty<PinyinToken>();

    [ObservableProperty]
    private string charQuizFeedback = string.Empty;

    [ObservableProperty]
    private bool charQuizAnswered;

    [ObservableProperty]
    private string pinyinQuizPrompt = string.Empty;

    [ObservableProperty]
    private string pinyinQuizFeedback = string.Empty;

    [ObservableProperty]
    private bool pinyinQuizAnswered;

    [ObservableProperty]
    private WordCard? currentReadCard;

    [ObservableProperty]
    private string readFeedback = string.Empty;

    [ObservableProperty]
    private bool readAnswered;

    [ObservableProperty]
    private int stars;

    [ObservableProperty]
    private int completedActivities;

    [ObservableProperty]
    private int totalActivities;

    [ObservableProperty]
    private double progressPercent;

    [ObservableProperty]
    private int charQuizCompleted;

    [ObservableProperty]
    private int pinyinQuizCompleted;

    [ObservableProperty]
    private int readCompleted;

    [ObservableProperty]
    private string syncMessage = string.Empty;

    public event Action<LevelSnapshot>? ProgressChanged;

    public int CardCount => Cards.Count;
    public string CharQuizStageText => $"识字 {CharQuizCompleted} / {CardCount}";
    public string PinyinQuizStageText => $"识拼音 {PinyinQuizCompleted} / {CardCount}";
    public string ReadStageText => $"跟读 {ReadCompleted} / {CardCount}";
    public double ProgressFraction => Math.Clamp(ProgressPercent / 100.0, 0, 1);
    public double CharQuizFraction => CardCount == 0 ? 0 : (double)CharQuizCompleted / CardCount;
    public double PinyinQuizFraction => CardCount == 0 ? 0 : (double)PinyinQuizCompleted / CardCount;
    public double ReadFraction => CardCount == 0 ? 0 : (double)ReadCompleted / CardCount;

    public bool IsStoryTab => SelectedTabIndex == 0;
    public bool IsCardsTab => SelectedTabIndex == 1;
    public bool IsCharQuizTab => SelectedTabIndex == 2;
    public bool IsPinyinQuizTab => SelectedTabIndex == 3;
    public bool IsReadTab => SelectedTabIndex == 4;

    public bool IsCharQuizComplete => CardCount > 0 && CharQuizCompleted >= CardCount;
    public bool IsPinyinQuizComplete => CardCount > 0 && PinyinQuizCompleted >= CardCount;
    public bool IsReadComplete => CardCount > 0 && ReadCompleted >= CardCount;
    public bool IsCharQuizRunning => !IsCharQuizComplete;
    public bool IsPinyinQuizRunning => !IsPinyinQuizComplete;
    public bool IsReadRunning => !IsReadComplete;

    [ObservableProperty]
    private string nextLevelId = string.Empty;

    [ObservableProperty]
    private string nextLevelTitle = string.Empty;

    public bool HasNextLevel => !string.IsNullOrEmpty(NextLevelId);

    public string NextLevelButtonText => HasNextLevel ? "进入下一关" : "回到选关";

    public string NextLevelHint => HasNextLevel
        ? $"下一关：{NextLevelTitle}"
        : "已经是最后一关";

    public void SetNextLevel(string? levelId, string title)
    {
        NextLevelId = levelId ?? string.Empty;
        NextLevelTitle = title;
        OnPropertyChanged(nameof(HasNextLevel));
        OnPropertyChanged(nameof(NextLevelButtonText));
        OnPropertyChanged(nameof(NextLevelHint));
    }

    public bool IsLevelComplete => IsCharQuizComplete && IsPinyinQuizComplete && IsReadComplete;
    public bool IsLevelIncomplete => !IsLevelComplete;
    public string ReadCompletionTitle => IsLevelComplete ? "本关完成！" : "跟读完成！";

    [RelayCommand]
    private void GoToIncompleteStage()
    {
        if (!IsCharQuizComplete)
        {
            SelectedTabIndex = 2;
            return;
        }

        if (!IsPinyinQuizComplete)
        {
            SelectedTabIndex = 3;
            return;
        }

        SelectedTabIndex = 4;
    }

    public ChildMainViewModel(LevelContent level, ProgressService progress, IAudioPlayer audio)
    {
        _level = level;
        _progress = progress;
        _audio = audio;

        Cards = new ObservableCollection<WordCard>(level.Cards);
        IntroSentences = new ObservableCollection<IntroSentence>(level.IntroSentences);
        LevelTitle = level.Title;
        LevelSubtitle = level.Subtitle;
        IntroFullText = level.IntroFullText;
        IntroFormattedText = BuildIntroFormattedText(level);

        SelectedTabIndex = Math.Clamp(_progress.GetLastTabIndex(), 0, 4);
        NextCharQuiz();
        NextPinyinQuiz();
        NextRead();
        _suppressTabSave = false;
        RefreshProgress();
    }

    [RelayCommand]
    private void SelectTab(string? index)
    {
        if (int.TryParse(index, out var value))
        {
            SelectedTabIndex = Math.Clamp(value, 0, 4);
        }
    }

    [RelayCommand]
    private void PlayCard(WordCard? card)
    {
        if (card is null) return;
        _progress.RecordExposure(card.Id);
        _audio.Play(card.AudioPath);
        RefreshProgress();
    }

    [RelayCommand]
    private void PlaySentence(IntroSentence? sentence)
    {
        if (sentence is null) return;
        _audio.Play(sentence.AudioPath);
    }

    [RelayCommand]
    private void PlayIntroFull() => _audio.Play(_level.IntroFullAudioPath);

    [RelayCommand]
    private void GoToCards()
    {
        _progress.MarkIntroCompleted();
        SelectedTabIndex = 1;
    }

    [RelayCommand]
    private void AnswerCharQuiz(QuizOption? option)
    {
        if (option is null || CharQuizAnswered || _lastCharQuizCard is null) return;
        if (option.State == "wrong") return;

        if (!option.IsCorrect)
        {
            option.State = "wrong";
            _progress.RecordAttempt(_lastCharQuizCard.Id, ProgressService.ActivityCharQuiz, false);
            CharQuizFeedback = "再试一次";
            RefreshProgress();
            return;
        }

        option.State = "correct";
        _progress.RecordAttempt(_lastCharQuizCard.Id, ProgressService.ActivityCharQuiz, true);
        CharQuizFeedback = "答对啦！";
        CharQuizAnswered = true;
        _audio.Play(_lastCharQuizCard.AudioPath);
        RefreshProgress();
    }

    [RelayCommand]
    private void NextCharQuiz()
    {
        if (IsCharQuizComplete) return;

        var card = PickCardForActivity(ProgressService.ActivityCharQuiz, _lastCharQuizCard?.Id);
        if (card is null) return;

        _lastCharQuizCard = card;
        CharQuizWordTokens = card.WordTokens;
        CharQuizFeedback = string.Empty;
        CharQuizAnswered = false;
        CharQuizOptions.Clear();
        foreach (var option in Shuffle(card.CharToPinyinOptions))
        {
            CharQuizOptions.Add(new QuizOption { Text = option, IsCorrect = option == card.Pinyin });
        }
    }

    [RelayCommand]
    private void AnswerPinyinQuiz(QuizOption? option)
    {
        if (option is null || PinyinQuizAnswered || _lastPinyinQuizCard is null) return;
        if (option.State == "wrong") return;

        if (!option.IsCorrect)
        {
            option.State = "wrong";
            _progress.RecordAttempt(_lastPinyinQuizCard.Id, ProgressService.ActivityPinyinQuiz, false);
            PinyinQuizFeedback = "再试一次";
            RefreshProgress();
            return;
        }

        option.State = "correct";
        _progress.RecordAttempt(_lastPinyinQuizCard.Id, ProgressService.ActivityPinyinQuiz, true);
        PinyinQuizFeedback = "答对啦！";
        PinyinQuizAnswered = true;
        _audio.Play(_lastPinyinQuizCard.AudioPath);
        RefreshProgress();
    }

    [RelayCommand]
    private void NextPinyinQuiz()
    {
        if (IsPinyinQuizComplete) return;

        var card = PickCardForActivity(ProgressService.ActivityPinyinQuiz, _lastPinyinQuizCard?.Id);
        if (card is null) return;

        _lastPinyinQuizCard = card;
        PinyinQuizPrompt = card.Pinyin;
        PinyinQuizFeedback = string.Empty;
        PinyinQuizAnswered = false;
        PinyinQuizOptions.Clear();
        foreach (var option in Shuffle(card.PinyinToCharOptions))
        {
            PinyinQuizOptions.Add(new QuizOption { Text = option, IsCorrect = option == card.Character });
        }
    }

    [RelayCommand]
    private void PlayRead()
    {
        if (CurrentReadCard is null) return;
        _audio.Play(CurrentReadCard.AudioPath);
    }

    [RelayCommand]
    private void ReadCorrect()
    {
        if (CurrentReadCard is null || ReadAnswered) return;
        _progress.RecordParentRead(CurrentReadCard.Id, true);
        ReadFeedback = "读对啦！";
        ReadAnswered = true;
        _audio.Play(CurrentReadCard.AudioPath);
        RefreshProgress();
    }

    [RelayCommand]
    private void NextRead()
    {
        if (IsReadComplete) return;

        var card = PickCardForActivity(ProgressService.ActivityRead, _lastReadCard?.Id);
        if (card is null) return;

        _lastReadCard = card;
        CurrentReadCard = card;
        ReadFeedback = string.Empty;
        ReadAnswered = false;
    }

    public void ResetLevelProgress()
    {
        _progress.ResetProgress();
        RefreshProgress();

        _lastCharQuizCard = null;
        _lastPinyinQuizCard = null;
        _lastReadCard = null;
        NextCharQuiz();
        NextPinyinQuiz();
        NextRead();
    }

    public void RefreshProgress()
    {
        Stars = _progress.GetStars();
        var counts = _progress.GetActivityCompletedCounts();
        CharQuizCompleted = counts.GetValueOrDefault(ProgressService.ActivityCharQuiz);
        PinyinQuizCompleted = counts.GetValueOrDefault(ProgressService.ActivityPinyinQuiz);
        ReadCompleted = counts.GetValueOrDefault(ProgressService.ActivityRead);

        var total = CardCount * 3;
        CompletedActivities = CharQuizCompleted + PinyinQuizCompleted + ReadCompleted;
        TotalActivities = total;
        ProgressPercent = total == 0 ? 0 : CompletedActivities * 100.0 / total;

        OnPropertyChanged(nameof(CardCount));
        OnPropertyChanged(nameof(CharQuizStageText));
        OnPropertyChanged(nameof(PinyinQuizStageText));
        OnPropertyChanged(nameof(ReadStageText));
        OnPropertyChanged(nameof(ProgressFraction));
        OnPropertyChanged(nameof(CharQuizFraction));
        OnPropertyChanged(nameof(PinyinQuizFraction));
        OnPropertyChanged(nameof(ReadFraction));
        OnPropertyChanged(nameof(IsCharQuizComplete));
        OnPropertyChanged(nameof(IsPinyinQuizComplete));
        OnPropertyChanged(nameof(IsReadComplete));
        OnPropertyChanged(nameof(IsCharQuizRunning));
        OnPropertyChanged(nameof(IsPinyinQuizRunning));
        OnPropertyChanged(nameof(IsReadRunning));
        OnPropertyChanged(nameof(IsLevelComplete));
        OnPropertyChanged(nameof(IsLevelIncomplete));
        OnPropertyChanged(nameof(ReadCompletionTitle));

        ProgressChanged?.Invoke(CreateSnapshot());
    }

    public ProgressService Progress => _progress;

    public string DeviceId => ChildRuntime.DeviceId;

    public LevelSnapshot CreateSnapshot()
    {
        return new LevelSnapshot(
            _level.PackId,
            _level.LevelId,
            _level.Title,
            Stars,
            CompletedActivities,
            TotalActivities,
            CharQuizCompleted,
            PinyinQuizCompleted,
            ReadCompleted,
            CardCount,
            DateTimeOffset.Now);
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsStoryTab));
        OnPropertyChanged(nameof(IsCardsTab));
        OnPropertyChanged(nameof(IsCharQuizTab));
        OnPropertyChanged(nameof(IsPinyinQuizTab));
        OnPropertyChanged(nameof(IsReadTab));

        if (_suppressTabSave) return;
        _progress.SaveLastTabIndex(value);
    }

    private WordCard? PickCardForActivity(string activityType, string? excludeId)
    {
        if (Cards.Count == 0) return null;

        var completed = _progress.GetCompletedWordIds(activityType);
        var pool = Cards.Where(card => !completed.Contains(card.Id)).ToList();

        if (pool.Count > 1 && excludeId is not null)
        {
            var filtered = pool.Where(card => card.Id != excludeId).ToList();
            if (filtered.Count > 0)
            {
                pool = filtered;
            }
        }

        // 完成一关后由完成面板接管，不再回到第一张卡片原地循环。
        if (pool.Count == 0)
        {
            return null;
        }

        return pool[_random.Next(pool.Count)];
    }

    private static FormattedString BuildIntroFormattedText(LevelContent level)
    {
        var targetChars = level.Cards
            .Select(card => card.Character)
            .Where(character => !string.IsNullOrEmpty(character))
            .Select(character => character[0])
            .ToHashSet();

        var text = level.IntroFullText;
        if (string.IsNullOrEmpty(text))
        {
            text = string.Concat(level.IntroSentences.Select(sentence => sentence.Text));
        }

        var formatted = new FormattedString();
        if (string.IsNullOrEmpty(text))
        {
            return formatted;
        }

        var index = 0;
        while (index < text.Length)
        {
            var isTarget = targetChars.Contains(text[index]);
            var start = index;
            while (index < text.Length && targetChars.Contains(text[index]) == isTarget)
            {
                index++;
            }

            formatted.Spans.Add(new Span
            {
                Text = text[start..index],
                TextColor = Color.FromArgb(isTarget ? "#D97706" : "#20242A"),
                FontAttributes = isTarget ? FontAttributes.Bold : FontAttributes.None
            });
        }

        return formatted;
    }

    private IReadOnlyList<string> Shuffle(IReadOnlyList<string> source)
    {
        var list = source.ToList();
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }
}

public sealed record LevelSnapshot(
    string PackId,
    string LevelId,
    string LevelTitle,
    int Stars,
    int CompletedActivities,
    int TotalActivities,
    int CharQuizCompleted,
    int PinyinQuizCompleted,
    int ReadCompleted,
    int CardCount,
    DateTimeOffset UpdatedAt);
