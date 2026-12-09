namespace PinYinLearn.Shared.Models;

public sealed class PinyinToken
{
    public string Char { get; init; } = string.Empty;
    public string Pinyin { get; init; } = string.Empty;
    public bool IsTarget { get; init; }
    public bool IsPunctuation => string.IsNullOrEmpty(Pinyin);
}
