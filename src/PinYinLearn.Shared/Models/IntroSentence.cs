namespace PinYinLearn.Shared.Models;

public sealed class IntroSentence
{
    public string Id { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
    public IReadOnlyList<PinyinToken> Tokens { get; init; } = Array.Empty<PinyinToken>();
    public string AudioPath { get; init; } = string.Empty;
}
