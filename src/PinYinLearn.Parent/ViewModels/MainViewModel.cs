using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PinYinLearn.Shared.Models;
using PinYinLearn.Parent.Services;
using PinYinLearn.Shared.Services;

namespace PinYinLearn.Parent.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly LevelContent _level;
    private readonly ProgressService _progress;
    private readonly AudioService _audio;
    private readonly Random _random = new();
    private WordCard? _lastCharQuizCard;
    private WordCard? _lastPinyinQuizCard;
    private WordCard? _lastReadCard;
    private bool _suppressTabSave = true;

    public ObservableCollection<WordCard> Cards { get; }
    public ObservableCollection<IntroSentence> IntroSentences { get; }
    public ObservableCollection<QuizOption> CharQuizOptions { get; } = new();
    public ObservableCollection<QuizOption> PinyinQuizOptions { get; } = new();
    public ProgressService Progress => _progress;
    public LevelJourneyViewModel Journey { get; } = new();
    public string LevelId => _level.LevelId;

    [ObservableProperty]
    private int selectedTabIndex;

    [ObservableProperty]
    private string levelTitle = string.Empty;

    [ObservableProperty]
    private string levelSubtitle = string.Empty;

    [ObservableProperty]
    private string introTitle = string.Empty;

    [ObservableProperty]
    private string introFullText = string.Empty;

    [ObservableProperty]
    private string charQuizPrompt = string.Empty;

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
    private int parentReadCount;

    [ObservableProperty]
    private int totalCards;

    [ObservableProperty]
    private double progressPercent;

    public MainViewModel(LevelContent level, ProgressService progress, AudioService audio)
    {
        _level = level;
        _progress = progress;
        _audio = audio;

        Cards = new ObservableCollection<WordCard>(level.Cards);
        IntroSentences = new ObservableCollection<IntroSentence>(level.IntroSentences);
        LevelTitle = level.Title;
        LevelSubtitle = level.Subtitle;
        IntroTitle = level.IntroTitle;
        IntroFullText = level.IntroFullText;
        TotalCards = Cards.Count;

        SelectedTabIndex = Math.Clamp(_progress.GetLastTabIndex(), 0, 4);
        NextCharQuiz();
        NextPinyinQuiz();
        NextRead();
        _suppressTabSave = false;
        RefreshProgress();
    }

    [RelayCommand]
    private void PlayCard(WordCard? card)
    {
        if (card is null) return;
        _progress.RecordExposure(card.Id);
        _audio.Play(card.AudioPath);
    }

    [RelayCommand]
    private void PlaySentence(IntroSentence? sentence)
    {
        if (sentence is null) return;
        _audio.Play(sentence.AudioPath);
    }

    [RelayCommand]
    private void PlayIntroFull()
    {
        _audio.Play(_level.IntroFullAudioPath);
    }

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

        var correct = option.IsCorrect;
        option.State = correct ? "correct" : "wrong";
        if (!correct)
        {
            var correctOption = CharQuizOptions.FirstOrDefault(item => item.IsCorrect);
            if (correctOption is not null) correctOption.State = "correct";
        }

        var firstCompleted = _progress.RecordAttempt(
            _lastCharQuizCard.Id, ProgressService.ActivityCharQuiz, correct);
        CharQuizFeedback = correct
            ? firstCompleted ? "答对了！获得一颗星。" : "答对了！再听一遍这个词。"
            : $"再看看，正确答案是 {_lastCharQuizCard.Pinyin}。";
        CharQuizAnswered = true;

        _audio.Play(_lastCharQuizCard.AudioPath);
        RefreshProgress();
    }

    [RelayCommand]
    private void NextCharQuiz()
    {
        var card = PickCardForActivity(ProgressService.ActivityCharQuiz, _lastCharQuizCard?.Id);
        _lastCharQuizCard = card;
        CharQuizPrompt = card.Character;
        CharQuizFeedback = string.Empty;
        CharQuizAnswered = false;

        CharQuizOptions.Clear();
        foreach (var option in Shuffle(card.CharToPinyinOptions))
        {
            CharQuizOptions.Add(new QuizOption
            {
                Text = option,
                IsCorrect = option == card.Pinyin
            });
        }
    }

    [RelayCommand]
    private void AnswerPinyinQuiz(QuizOption? option)
    {
        if (option is null || PinyinQuizAnswered || _lastPinyinQuizCard is null) return;

        var correct = option.IsCorrect;
        option.State = correct ? "correct" : "wrong";
        if (!correct)
        {
            var correctOption = PinyinQuizOptions.FirstOrDefault(item => item.IsCorrect);
            if (correctOption is not null) correctOption.State = "correct";
        }

        var firstCompleted = _progress.RecordAttempt(
            _lastPinyinQuizCard.Id, ProgressService.ActivityPinyinQuiz, correct);
        PinyinQuizFeedback = correct
            ? firstCompleted ? "答对了！获得一颗星。" : "答对了！再听一遍这个词。"
            : $"再看看，正确答案是 {_lastPinyinQuizCard.Character}。";
        PinyinQuizAnswered = true;

        _audio.Play(_lastPinyinQuizCard.AudioPath);
        RefreshProgress();
    }

    [RelayCommand]
    private void NextPinyinQuiz()
    {
        var card = PickCardForActivity(ProgressService.ActivityPinyinQuiz, _lastPinyinQuizCard?.Id);
        _lastPinyinQuizCard = card;
        PinyinQuizPrompt = card.Pinyin;
        PinyinQuizFeedback = string.Empty;
        PinyinQuizAnswered = false;

        PinyinQuizOptions.Clear();
        foreach (var option in Shuffle(card.PinyinToCharOptions))
        {
            PinyinQuizOptions.Add(new QuizOption
            {
                Text = option,
                IsCorrect = option == card.Character
            });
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
        var firstCompleted = _progress.RecordParentRead(CurrentReadCard.Id, true);
        ReadFeedback = firstCompleted ? "读对了，得到一颗星！" : "读对了，真棒！";
        ReadAnswered = true;
        _audio.Play(CurrentReadCard.AudioPath);
        RefreshProgress();
    }

    [RelayCommand]
    private void ReadRetry()
    {
        if (CurrentReadCard is null || ReadAnswered) return;
        _progress.RecordParentRead(CurrentReadCard.Id, false);
        ReadFeedback = "已记录：再练一次。";
        ReadAnswered = true;
        RefreshProgress();
    }

    [RelayCommand]
    private void NextRead()
    {
        var card = PickCardForActivity(ProgressService.ActivityRead, _lastReadCard?.Id);
        _lastReadCard = card;
        CurrentReadCard = card;
        ReadFeedback = string.Empty;
        ReadAnswered = false;
    }

    public void RefreshProgress()
    {
        Stars = _progress.GetStars();
        ParentReadCount = _progress.GetParentReadCorrectCount();
        TotalCards = Cards.Count;
        var overall = _progress.GetOverallActivityProgress(TotalCards);
        ProgressPercent = overall.Total == 0 ? 0 : overall.Completed * 100.0 / overall.Total;
        RefreshJourney();
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        if (_suppressTabSave) return;
        _progress.SaveLastTabIndex(value);
        RefreshJourney();
    }

    private void RefreshJourney()
    {
        var currentStageIndex = SelectedTabIndex switch
        {
            2 => 0,
            3 => 1,
            4 => 2,
            _ => -1
        };
        Journey.Update(
            Cards.Count,
            _progress.GetActivityCompletedCounts(),
            Stars,
            currentStageIndex);
    }

    private WordCard PickCardForActivity(string activityType, string? excludeId)
    {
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

        if (pool.Count == 0)
        {
            pool = Cards.Where(card => card.Id != excludeId).ToList();
        }

        if (pool.Count == 0)
        {
            pool = Cards.ToList();
        }

        return pool[_random.Next(pool.Count)];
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
