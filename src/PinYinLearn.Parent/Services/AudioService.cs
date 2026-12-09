using System.IO;
using NAudio.Wave;
using PinYinLearn.Shared.Services;

namespace PinYinLearn.Parent.Services;

public sealed class AudioService : IAudioPlayer, IDisposable
{
    private WaveOutEvent? _output;
    private AudioFileReader? _reader;

    public void Play(string audioPath)
    {
        if (string.IsNullOrWhiteSpace(audioPath) || !File.Exists(audioPath))
        {
            return;
        }

        Stop();

        _reader = new AudioFileReader(audioPath);
        _output = new WaveOutEvent();
        _output.Init(_reader);
        _output.Play();
    }

    private void Stop()
    {
        if (_output is not null)
        {
            _output.Stop();
            _output.Dispose();
            _output = null;
        }

        if (_reader is not null)
        {
            _reader.Dispose();
            _reader = null;
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
