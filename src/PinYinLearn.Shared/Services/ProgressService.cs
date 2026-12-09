using System.Data;
using System.Data.Common;
using System.IO;
using Microsoft.EntityFrameworkCore;
using PinYinLearn.Shared.Data;
using PinYinLearn.Shared.Models;

namespace PinYinLearn.Shared.Services;

public sealed class ProgressService : IDisposable
{
    public const string ActivityCharQuiz = "char-quiz";
    public const string ActivityPinyinQuiz = "pinyin-quiz";
    public const string ActivityRead = "read";

    private static readonly string[] LearningActivities =
    {
        ActivityCharQuiz,
        ActivityPinyinQuiz,
        ActivityRead
    };

    private readonly string _packId;
    private readonly string _levelId;
    private readonly AppDbContext _db;
    private readonly Learner _learner;

    public ProgressService(string packId, string levelId, string? databasePath = null)
    {
        _packId = packId;
        _levelId = levelId;

        var dbPath = databasePath;
        if (string.IsNullOrWhiteSpace(dbPath))
        {
            var dataDirectory = Path.Combine(AppContext.BaseDirectory, "Data");
            Directory.CreateDirectory(dataDirectory);
            dbPath = Path.Combine(dataDirectory, "pinyinlearn.db");
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;

        _db = new AppDbContext(options);
        _db.Database.EnsureCreated();
        EnsurePackSchema();

        _learner = _db.Learners.FirstOrDefault() ?? new Learner();
        if (_learner.Id == 0)
        {
            _db.Learners.Add(_learner);
            _db.SaveChanges();
        }

        if (!_db.AppSettings.Any(settings => settings.LearnerId == _learner.Id))
        {
            _db.AppSettings.Add(new AppSettings { LearnerId = _learner.Id });
            _db.SaveChanges();
        }

        GetLevel();
    }

    public string PackId => _packId;
    public string LevelId => _levelId;
    public string LearnerName => _learner.Name;

    public void RecordExposure(string wordId)
    {
        var progress = GetOrCreateWord(wordId);
        progress.ExposureCount += 1;
        progress.LastSeenAt = DateTime.Now;

        var level = GetLevel();
        level.CardsListened += 1;
        level.UpdatedAt = DateTime.Now;

        _db.SaveChanges();
    }

    public bool RecordAttempt(string wordId, string activityType, bool correct)
    {
        var progress = GetOrCreateWord(wordId);
        if (correct)
        {
            progress.CorrectCount += 1;
        }
        else
        {
            progress.WrongCount += 1;
        }
        progress.LastSeenAt = DateTime.Now;

        _db.Attempts.Add(new Attempt
        {
            LearnerId = _learner.Id,
            PackId = _packId,
            LevelId = _levelId,
            WordId = wordId,
            ActivityType = GetActivityDisplayName(activityType),
            Correct = correct,
            CreatedAt = DateTime.Now
        });

        var firstCompleted = UpdateActivityProgress(wordId, activityType, correct);

        var level = GetLevel();
        level.QuizAttempts += 1;
        if (correct)
        {
            level.QuizCorrect += 1;
        }
        if (firstCompleted)
        {
            level.Stars += 1;
        }
        level.UpdatedAt = DateTime.Now;

        _db.SaveChanges();
        return firstCompleted;
    }

    public bool RecordParentRead(string wordId, bool correct)
    {
        var progress = GetOrCreateWord(wordId);

        if (correct)
        {
            progress.ParentReadCorrect += 1;
            progress.LastParentReadAt = DateTime.Now;
            progress.MasteryLevel = Math.Min(3, progress.MasteryLevel + 1);
        }
        else
        {
            progress.ParentReadWrong += 1;
            progress.MasteryLevel = 0;
        }

        _db.Attempts.Add(new Attempt
        {
            LearnerId = _learner.Id,
            PackId = _packId,
            LevelId = _levelId,
            WordId = wordId,
            ActivityType = "家长确认读",
            Correct = correct,
            CreatedAt = DateTime.Now
        });

        var firstCompleted = UpdateActivityProgress(wordId, ActivityRead, correct);

        var level = GetLevel();
        if (firstCompleted)
        {
            level.ReadConfirmed += 1;
            level.Stars += 1;
        }
        level.UpdatedAt = DateTime.Now;

        _db.SaveChanges();
        return firstCompleted;
    }

    public void MarkIntroCompleted()
    {
        var level = GetLevel();
        if (!level.IntroCompleted)
        {
            level.IntroCompleted = true;
            level.UpdatedAt = DateTime.Now;
            _db.SaveChanges();
        }
    }

    public int GetParentReadCorrectCount()
    {
        return _db.WordActivityProgresses
            .Count(progress => progress.LearnerId == _learner.Id
                               && progress.PackId == _packId
                               && progress.LevelId == _levelId
                               && progress.ActivityType == ActivityRead
                               && progress.Completed);
    }

    public HashSet<string> GetParentReadIds()
    {
        return GetCompletedWordIds(ActivityRead);
    }

    public HashSet<string> GetCompletedWordIds(string activityType)
    {
        return _db.WordActivityProgresses
            .AsNoTracking()
            .Where(progress => progress.LearnerId == _learner.Id
                               && progress.PackId == _packId
                               && progress.LevelId == _levelId
                               && progress.ActivityType == activityType
                               && progress.Completed)
            .Select(progress => progress.WordId)
            .ToHashSet();
    }

    public IReadOnlyDictionary<string, int> GetActivityCompletedCounts()
    {
        return _db.WordActivityProgresses
            .AsNoTracking()
            .Where(progress => progress.LearnerId == _learner.Id
                               && progress.PackId == _packId
                               && progress.LevelId == _levelId
                               && progress.Completed)
            .GroupBy(progress => progress.ActivityType)
            .Select(group => new { ActivityType = group.Key, Count = group.Count() })
            .ToDictionary(item => item.ActivityType, item => item.Count);
    }

    public (int Completed, int Total) GetOverallActivityProgress(int totalCards)
    {
        var completed = _db.WordActivityProgresses
            .Count(progress => progress.LearnerId == _learner.Id
                               && progress.PackId == _packId
                               && progress.LevelId == _levelId
                               && LearningActivities.Contains(progress.ActivityType)
                               && progress.Completed);
        return (completed, Math.Max(0, totalCards) * LearningActivities.Length);
    }

    public int GetLastTabIndex() => GetLevel().LastTabIndex;

    public void SaveLastTabIndex(int tabIndex)
    {
        var clamped = Math.Clamp(tabIndex, 0, 4);
        var level = GetLevel();
        if (level.LastTabIndex == clamped)
        {
            return;
        }

        level.LastTabIndex = clamped;
        level.UpdatedAt = DateTime.Now;
        _db.SaveChanges();
    }

    public int GetStars() => GetLevel().Stars;
    public int GetQuizCorrect() => GetLevel().QuizCorrect;
    public int GetQuizAttempts() => GetLevel().QuizAttempts;
    public int GetCardsListened() => GetLevel().CardsListened;

    public ProgressSummary GetSummary(int totalCards)
    {
        var level = GetLevel();
        var activityProgress = GetOverallActivityProgress(totalCards);
        return new ProgressSummary(
            _learner.Name,
            level.Stars,
            GetParentReadCorrectCount(),
            totalCards,
            level.QuizCorrect,
            level.QuizAttempts,
            level.CardsListened,
            level.IntroCompleted,
            activityProgress.Completed,
            activityProgress.Total);
    }

    public IReadOnlyList<LevelOverview> GetLevelOverviews(IReadOnlyList<PackLevelRef> levels)
    {
        var levelRows = _db.LevelProgresses
            .AsNoTracking()
            .Where(item => item.LearnerId == _learner.Id && item.PackId == _packId)
            .ToList();

        var activityRows = _db.WordActivityProgresses
            .AsNoTracking()
            .Where(item => item.LearnerId == _learner.Id
                           && item.PackId == _packId
                           && item.Completed
                           && LearningActivities.Contains(item.ActivityType))
            .Select(item => new { item.LevelId, item.ActivityType })
            .ToList();

        return levels
            .OrderBy(level => level.Order)
            .Select(level =>
            {
                var progress = levelRows.FirstOrDefault(item => item.LevelId == level.LevelId);
                var rows = activityRows.Where(item => item.LevelId == level.LevelId).ToList();
                var cardCount = Math.Max(0, level.CardCount);
                var total = cardCount * LearningActivities.Length;
                var charQuiz = rows.Count(item => item.ActivityType == ActivityCharQuiz);
                var pinyinQuiz = rows.Count(item => item.ActivityType == ActivityPinyinQuiz);
                var read = rows.Count(item => item.ActivityType == ActivityRead);
                var completed = rows.Count;
                var percent = total == 0 ? 0 : completed * 100.0 / total;
                var status = completed == 0 && progress?.IntroCompleted != true && (progress?.CardsListened ?? 0) == 0
                    ? "未开始"
                    : total > 0 && completed >= total
                        ? "已完成"
                        : "学习中";

                return new LevelOverview(
                    level.LevelId,
                    level.Title,
                    level.Subtitle,
                    level.Order,
                    level.LevelId == _levelId,
                    progress?.Stars ?? 0,
                    cardCount,
                    charQuiz,
                    pinyinQuiz,
                    read,
                    completed,
                    total,
                    percent,
                    status,
                    progress?.IntroCompleted ?? false,
                    progress?.CardsListened ?? 0);
            })
            .ToList();
    }

    public void ResetProgress()
    {
        _db.Attempts.RemoveRange(_db.Attempts.Where(attempt =>
            attempt.LearnerId == _learner.Id
            && attempt.PackId == _packId
            && attempt.LevelId == _levelId));
        _db.WordActivityProgresses.RemoveRange(_db.WordActivityProgresses.Where(progress =>
            progress.LearnerId == _learner.Id
            && progress.PackId == _packId
            && progress.LevelId == _levelId));
        _db.WordProgresses.RemoveRange(_db.WordProgresses.Where(progress =>
            progress.LearnerId == _learner.Id
            && progress.PackId == _packId
            && progress.LevelId == _levelId));
        _db.LevelProgresses.RemoveRange(_db.LevelProgresses.Where(progress =>
            progress.LearnerId == _learner.Id
            && progress.PackId == _packId
            && progress.LevelId == _levelId));
        _db.SaveChanges();
        GetLevel();
    }

    private WordProgress GetOrCreateWord(string wordId)
    {
        var progress = _db.WordProgresses
            .FirstOrDefault(item => item.LearnerId == _learner.Id
                                    && item.PackId == _packId
                                    && item.LevelId == _levelId
                                    && item.WordId == wordId);

        if (progress is not null)
        {
            return progress;
        }

        progress = new WordProgress
        {
            LearnerId = _learner.Id,
            PackId = _packId,
            LevelId = _levelId,
            WordId = wordId,
            NextReviewAt = DateTime.Now.AddDays(1)
        };
        _db.WordProgresses.Add(progress);
        return progress;
    }

    private bool UpdateActivityProgress(string wordId, string activityType, bool correct)
    {
        var progress = _db.WordActivityProgresses
            .FirstOrDefault(item => item.LearnerId == _learner.Id
                                    && item.PackId == _packId
                                    && item.LevelId == _levelId
                                    && item.WordId == wordId
                                    && item.ActivityType == activityType);

        if (progress is null)
        {
            progress = new WordActivityProgress
            {
                LearnerId = _learner.Id,
                PackId = _packId,
                LevelId = _levelId,
                WordId = wordId,
                ActivityType = activityType
            };
            _db.WordActivityProgresses.Add(progress);
        }

        progress.Attempts += 1;
        if (correct)
        {
            progress.Correct += 1;
        }

        var firstCompleted = correct && !progress.Completed;
        if (firstCompleted)
        {
            progress.Completed = true;
            progress.FirstCompletedAt = DateTime.Now;
        }
        progress.UpdatedAt = DateTime.Now;

        return firstCompleted;
    }

    private LevelProgress GetLevel()
    {
        var level = _db.LevelProgresses
            .FirstOrDefault(item => item.LearnerId == _learner.Id
                                    && item.PackId == _packId
                                    && item.LevelId == _levelId);

        if (level is not null)
        {
            return level;
        }

        level = new LevelProgress
        {
            LearnerId = _learner.Id,
            PackId = _packId,
            LevelId = _levelId
        };
        _db.LevelProgresses.Add(level);
        _db.SaveChanges();
        return level;
    }

    private static string GetActivityDisplayName(string activityType)
    {
        return activityType switch
        {
            ActivityCharQuiz => "看字选拼音",
            ActivityPinyinQuiz => "看拼音选字",
            ActivityRead => "家长确认读",
            _ => activityType
        };
    }

    private void EnsurePackSchema()
    {
        var connection = _db.Database.GetDbConnection();
        var wasClosed = connection.State != ConnectionState.Open;
        if (wasClosed)
        {
            connection.Open();
        }

        try
        {
            EnsureColumn(connection, "WordProgresses", "PackId", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(connection, "WordProgresses", "LevelId", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(connection, "Attempts", "PackId", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(connection, "Attempts", "LevelId", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(connection, "LevelProgresses", "PackId", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(connection, "LevelProgresses", "LastTabIndex", "INTEGER NOT NULL DEFAULT 0");

            Execute(connection, """
                CREATE TABLE IF NOT EXISTS "WordActivityProgresses" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_WordActivityProgresses" PRIMARY KEY AUTOINCREMENT,
                    "LearnerId" INTEGER NOT NULL,
                    "PackId" TEXT NOT NULL,
                    "LevelId" TEXT NOT NULL,
                    "WordId" TEXT NOT NULL,
                    "ActivityType" TEXT NOT NULL,
                    "Completed" INTEGER NOT NULL,
                    "Attempts" INTEGER NOT NULL,
                    "Correct" INTEGER NOT NULL,
                    "FirstCompletedAt" TEXT NULL,
                    "UpdatedAt" TEXT NOT NULL
                )
                """);

            // 旧版本只按 WordId/LevelId 记录，升级时归入当前默认关卡。
            Execute(
                connection,
                "UPDATE WordProgresses SET PackId = @packId, LevelId = @levelId WHERE PackId = ''",
                ("@packId", _packId),
                ("@levelId", _levelId));
            Execute(
                connection,
                "UPDATE Attempts SET PackId = @packId, LevelId = @levelId WHERE PackId = ''",
                ("@packId", _packId),
                ("@levelId", _levelId));
            Execute(
                connection,
                "UPDATE LevelProgresses SET PackId = @packId, LevelId = @levelId WHERE PackId = ''",
                ("@packId", _packId),
                ("@levelId", _levelId));

            Execute(connection, "DROP INDEX IF EXISTS IX_WordProgresses_LearnerId_WordId");
            Execute(connection, "DROP INDEX IF EXISTS IX_LevelProgresses_LearnerId_LevelId");
            Execute(connection,
                "CREATE UNIQUE INDEX IF NOT EXISTS IX_WordProgresses_LearnerId_PackId_LevelId_WordId " +
                "ON WordProgresses (LearnerId, PackId, LevelId, WordId)");
            Execute(connection,
                "CREATE UNIQUE INDEX IF NOT EXISTS IX_LevelProgresses_LearnerId_PackId_LevelId " +
                "ON LevelProgresses (LearnerId, PackId, LevelId)");
            Execute(connection,
                "CREATE UNIQUE INDEX IF NOT EXISTS " +
                "IX_WordActivityProgresses_LearnerId_PackId_LevelId_WordId_ActivityType " +
                "ON WordActivityProgresses (LearnerId, PackId, LevelId, WordId, ActivityType)");

            // 旧的“读对了”记录直接迁移为跟读活动完成，星星已在 LevelProgress 中累计。
            Execute(connection, """
                INSERT INTO "WordActivityProgresses"
                    ("LearnerId", "PackId", "LevelId", "WordId", "ActivityType",
                     "Completed", "Attempts", "Correct", "FirstCompletedAt", "UpdatedAt")
                SELECT w."LearnerId", w."PackId", w."LevelId", w."WordId", 'read', 1,
                       w."ParentReadCorrect", w."ParentReadCorrect",
                       COALESCE(w."LastParentReadAt", w."LastSeenAt", CURRENT_TIMESTAMP),
                       COALESCE(w."LastParentReadAt", w."LastSeenAt", CURRENT_TIMESTAMP)
                FROM "WordProgresses" w
                WHERE w."ParentReadCorrect" > 0
                  AND NOT EXISTS (
                      SELECT 1 FROM "WordActivityProgresses" a
                      WHERE a."LearnerId" = w."LearnerId"
                        AND a."PackId" = w."PackId"
                        AND a."LevelId" = w."LevelId"
                        AND a."WordId" = w."WordId"
                        AND a."ActivityType" = 'read')
                """);
        }
        finally
        {
            if (wasClosed)
            {
                connection.Close();
            }
        }
    }

    private static void EnsureColumn(
        DbConnection connection,
        string table,
        string column,
        string definition)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table}\")";
        var exists = false;
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
        }

        if (!exists)
        {
            Execute(connection, $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition}");
        }
    }

    private static void Execute(
        DbConnection connection,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        _db.Dispose();
    }
}

public sealed record ProgressSummary(
    string LearnerName,
    int Stars,
    int ParentReadCount,
    int TotalCards,
    int QuizCorrect,
    int QuizAttempts,
    int CardsListened,
    bool IntroCompleted,
    int CompletedActivities,
    int TotalActivities);

public sealed record LevelOverview(
    string LevelId,
    string Title,
    string Subtitle,
    int Order,
    bool IsCurrent,
    int Stars,
    int CardCount,
    int CharQuizCompleted,
    int PinyinQuizCompleted,
    int ReadCompleted,
    int CompletedActivities,
    int TotalActivities,
    double ProgressPercent,
    string StatusText,
    bool IntroCompleted,
    int CardsListened);
