using Android.Media;
using PinYinLearn.Shared.Services;

namespace PinYinLearn.Child.Services;

public sealed class AndroidAudioPlayer : IAudioPlayer, IDisposable
{
    private MediaPlayer? _player;

    public void Play(string audioPath)
    {
        if (string.IsNullOrWhiteSpace(audioPath) || !File.Exists(audioPath))
        {
            return;
        }

        Stop();

        var player = new MediaPlayer();
        player.SetDataSource(audioPath);
        player.Prepare();
        player.Completion += (_, _) => Stop();
        player.Start();
        _player = player;
    }

    private void Stop()
    {
        if (_player is null)
        {
            return;
        }

        try
        {
            if (_player.IsPlaying)
            {
                _player.Stop();
            }
        }
        catch (Java.Lang.IllegalStateException)
        {
            // 播放器已被系统回收时忽略。
        }
        finally
        {
            _player.Release();
            _player.Dispose();
            _player = null;
        }
    }

    public void Dispose() => Stop();
}
