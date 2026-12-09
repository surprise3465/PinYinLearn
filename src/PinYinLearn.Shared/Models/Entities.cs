namespace PinYinLearn.Shared.Models;

public sealed class Learner
{
    public int Id { get; set; }
    public string Name { get; set; } = "小朋友";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public sealed class WordProgress
{
    public int Id { get; set; }
    public int LearnerId { get; set; }
    public string PackId { get; set; } = string.Empty;
    public string LevelId { get; set; } = string.Empty;
    public string WordId { get; set; } = string.Empty;
    public int ExposureCount { get; set; }
    public int CorrectCount { get; set; }
    public int WrongCount { get; set; }
    public int ParentReadCorrect { get; set; }
    public int ParentReadWrong { get; set; }
    public DateTime? LastSeenAt { get; set; }
    public DateTime? LastParentReadAt { get; set; }
    public int MasteryLevel { get; set; }
    public DateTime? NextReviewAt { get; set; }
}

public sealed class Attempt
{
    public int Id { get; set; }
    public int LearnerId { get; set; }
    public string PackId { get; set; } = string.Empty;
    public string LevelId { get; set; } = string.Empty;
    public string WordId { get; set; } = string.Empty;
    public string ActivityType { get; set; } = string.Empty;
    public bool Correct { get; set; }
    public int LatencyMs { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public sealed class LevelProgress
{
    public int Id { get; set; }
    public int LearnerId { get; set; }
    public string PackId { get; set; } = string.Empty;
    public string LevelId { get; set; } = string.Empty;
    public bool IntroCompleted { get; set; }
    public int CardsListened { get; set; }
    public int QuizAttempts { get; set; }
    public int QuizCorrect { get; set; }
    public int ReadConfirmed { get; set; }
    public int Stars { get; set; }
    public int LastTabIndex { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

public sealed class WordActivityProgress
{
    public int Id { get; set; }
    public int LearnerId { get; set; }
    public string PackId { get; set; } = string.Empty;
    public string LevelId { get; set; } = string.Empty;
    public string WordId { get; set; } = string.Empty;
    public string ActivityType { get; set; } = string.Empty;
    public bool Completed { get; set; }
    public int Attempts { get; set; }
    public int Correct { get; set; }
    public DateTime? FirstCompletedAt { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

public sealed class AppSettings
{
    public int Id { get; set; }
    public int LearnerId { get; set; }
    public double Volume { get; set; } = 0.9;
    public double BackgroundOpacity { get; set; } = 0.12;
    public int DailyGoal { get; set; } = 10;
}
