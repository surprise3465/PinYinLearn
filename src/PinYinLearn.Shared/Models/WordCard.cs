namespace PinYinLearn.Shared.Models;

public sealed class WordCard
{
    public string Id { get; init; } = string.Empty;
    public string Character { get; init; } = string.Empty;
    public string Pinyin { get; init; } = string.Empty;
    public string Word { get; init; } = string.Empty;
    public IReadOnlyList<PinyinToken> CharacterTokens { get; init; } = Array.Empty<PinyinToken>();
    public IReadOnlyList<PinyinToken> WordTokens { get; init; } = Array.Empty<PinyinToken>();
    public string AudioPath { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public IReadOnlyList<string> CharToPinyinOptions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> PinyinToCharOptions { get; init; } = Array.Empty<string>();

    public string WordPinyin => string.Join(" ", WordTokens.Select(token => token.Pinyin));
}
