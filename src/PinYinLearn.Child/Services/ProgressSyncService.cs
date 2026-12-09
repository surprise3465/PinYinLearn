using System.Net.Http.Json;
using PinYinLearn.Child.ViewModels;

namespace PinYinLearn.Child.Services;

/// <summary>
/// 把本机学习进度推送给家长端。开发期通过 adb reverse 让 127.0.0.1:5088 指向电脑上的服务端。
/// </summary>
public sealed class ProgressSyncService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task PushAsync(LevelSnapshot snapshot)
    {
        if (!await _gate.WaitAsync(0))
        {
            return;
        }

        try
        {
            var payload = new
            {
                deviceId = ChildRuntime.DeviceId,
                deviceName = DeviceInfo.Current.Name,
                snapshot.PackId,
                snapshot.LevelId,
                snapshot.LevelTitle,
                snapshot.Stars,
                snapshot.CompletedActivities,
                snapshot.TotalActivities,
                snapshot.CharQuizCompleted,
                snapshot.PinyinQuizCompleted,
                snapshot.ReadCompleted,
                snapshot.CardCount,
                UpdatedAt = DateTimeOffset.Now
            };

            using var response = await Http.PostAsJsonAsync(
                $"{ChildRuntime.ServerBaseUrl}/api/child/progress",
                payload);
        }
        catch (Exception)
        {
            // 离线时静默失败，进度仍保存在本机 SQLite。
        }
        finally
        {
            _gate.Release();
        }
    }
}
