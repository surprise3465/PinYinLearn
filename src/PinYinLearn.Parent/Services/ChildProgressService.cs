using System.Net.Http;
using System.Text.Json;

namespace PinYinLearn.Parent.Services;

/// <summary>
/// 读取儿童端上报到本机服务端的学情汇总。家长端只做展示，不保存原始答题数据。
/// </summary>
public sealed class ChildProgressService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;

    public ChildProgressService(string serverUrl)
    {
        _http = new HttpClient
        {
            BaseAddress = new Uri(serverUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(4)
        };
    }

    public async Task<IReadOnlyList<ChildDeviceProgress>> GetDevicesAsync(
        CancellationToken cancellationToken = default)
    {
        var json = await _http.GetStringAsync("api/child/devices", cancellationToken);
        return JsonSerializer.Deserialize<List<ChildDeviceProgress>>(json, JsonOptions)
               ?? new List<ChildDeviceProgress>();
    }

    public void Dispose()
    {
        _http.Dispose();
    }
}

public sealed class ChildDeviceProgress
{
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string PackId { get; set; } = string.Empty;
    public string LevelId { get; set; } = string.Empty;
    public string LevelTitle { get; set; } = string.Empty;
    public int Stars { get; set; }
    public int CompletedActivities { get; set; }
    public int TotalActivities { get; set; }
    public int CharQuizCompleted { get; set; }
    public int PinyinQuizCompleted { get; set; }
    public int ReadCompleted { get; set; }
    public int CardCount { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public string StarsText => $"★ {Stars}";
    public string StageText =>
        $"识字 {CharQuizCompleted}/{CardCount} · 识拼音 {PinyinQuizCompleted}/{CardCount} · 跟读 {ReadCompleted}/{CardCount}";
    public string ActivityText => $"活动 {CompletedActivities}/{TotalActivities}";
    public string UpdatedText => $"更新于 {UpdatedAt.ToLocalTime():MM-dd HH:mm}";
}
