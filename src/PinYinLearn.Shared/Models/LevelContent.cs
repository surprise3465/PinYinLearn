namespace PinYinLearn.Shared.Models;

public sealed class LevelContent
{
    public string PackId { get; init; } = string.Empty;
    public string LevelId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string IntroTitle { get; init; } = string.Empty;
    public string IntroFullText { get; init; } = string.Empty;
    public string IntroFullAudioPath { get; init; } = string.Empty;
    public IReadOnlyList<IntroSentence> IntroSentences { get; init; } = Array.Empty<IntroSentence>();
    public IReadOnlyList<WordCard> Cards { get; init; } = Array.Empty<WordCard>();
}
