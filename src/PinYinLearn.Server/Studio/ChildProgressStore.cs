using System.Text.Json;
using System.Text.RegularExpressions;

namespace PinYinLearn.Server.Studio;

public sealed record ChildProgressReport(
    string DeviceId,
    string DeviceName,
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

/// <summary>
/// 儿童端学习进度的落盘存储。家长端只读取汇总，不保存儿童姓名等信息。
/// </summary>
public sealed class ChildProgressStore
{
    private static readonly Regex DeviceIdPattern = new("^[A-Za-z0-9_.-]{2,80}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _root;
    private readonly ILogger<ChildProgressStore> _logger;

    public ChildProgressStore(IHostEnvironment environment, ILogger<ChildProgressStore> logger)
    {
        _root = Path.Combine(environment.ContentRootPath, "Content", "_child", "devices");
        _logger = logger;
        Directory.CreateDirectory(_root);
    }

    public ChildProgressReport Save(ChildProgressReport report)
    {
        if (!DeviceIdPattern.IsMatch(report.DeviceId))
        {
            throw new StudioException("设备编号不合法。", "DEVICE_ID_INVALID");
        }

        var path = Path.Combine(_root, $"{report.DeviceId}.json");
        var stored = report with { UpdatedAt = DateTimeOffset.Now };
        File.WriteAllText(path, JsonSerializer.Serialize(stored, JsonOptions));
        _logger.LogInformation(
            "Child progress saved: {Device} {Level} {Stars}",
            report.DeviceId,
            report.LevelTitle,
            report.Stars);
        return stored;
    }

    public IReadOnlyList<ChildProgressReport> List()
    {
        var result = new List<ChildProgressReport>();
        foreach (var path in Directory.EnumerateFiles(_root, "*.json"))
        {
            try
            {
                var report = JsonSerializer.Deserialize<ChildProgressReport>(
                    File.ReadAllText(path), JsonOptions);
                if (report is not null)
                {
                    result.Add(report);
                }
            }
            catch (JsonException)
            {
                // 跳过损坏的记录。
            }
        }

        return result.OrderByDescending(item => item.UpdatedAt).ToList();
    }
}
