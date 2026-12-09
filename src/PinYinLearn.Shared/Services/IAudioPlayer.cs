namespace PinYinLearn.Shared.Services;

public interface IAudioPlayer
{
    void Play(string audioPath);
}

public interface IAudioPlayerFactory
{
    IAudioPlayer Create();
}
