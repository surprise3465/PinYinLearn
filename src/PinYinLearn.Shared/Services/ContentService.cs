using System.IO;
using System.Text.Json;
using PinYinLearn.Shared.Models;

namespace PinYinLearn.Shared.Services;

public sealed class ContentService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public LevelContent LoadLevel(LoadedPack pack, string? levelId = null)
    {
        var resolvedLevelId = levelId ?? pack.LevelId;
        if (!pack.Manifest.Levels.Any(level => level.LevelId == resolvedLevelId))
        {
            throw new InvalidOperationException($"素材包 {pack.Manifest.PackId} 中不存在关卡 {resolvedLevelId}。");
        }

        var levelPath = Path.Combine(pack.RootPath, "levels", $"{resolvedLevelId}.json");
        if (!File.Exists(levelPath))
        {
            throw new FileNotFoundException($"找不到关卡文件：{levelPath}");
        }

        var dto = JsonSerializer.Deserialize<LevelDto>(File.ReadAllText(levelPath), JsonOptions)
                  ?? throw new InvalidOperationException("关卡文件格式不正确。");

        var cards = dto.Cards
            .Select(card => new WordCard
            {
                Id = card.Id,
                Character = card.Character,
                Pinyin = card.Pinyin,
                Word = card.Word,
                CharacterTokens = new[]
                {
                    new PinyinToken { Char = card.Character, Pinyin = card.Pinyin, IsTarget = true }
                },
                WordTokens = card.WordTokens
                    .Select((token, index) => new PinyinToken
                    {
                        Char = token.Char,
                        Pinyin = token.Pinyin,
                        IsTarget = index == card.TargetIndex
                    })
                    .ToList(),
                AudioPath = ResolveAssetPath(pack, card.AudioAssetId),
                Category = card.Category,
                CharToPinyinOptions = card.CharToPinyinOptions,
                PinyinToCharOptions = card.PinyinToCharOptions
            })
            .ToList();

        // 故事里的目标字用不同颜色标出来，孩子才知道这一关重点学哪几个字。
        var targetChars = cards
            .Select(card => card.Character)
            .Where(character => !string.IsNullOrEmpty(character))
            .ToHashSet(StringComparer.Ordinal);

        var introSentences = dto.Intro.Sentences
            .Select(sentence => new IntroSentence
            {
                Id = sentence.Id,
                Text = sentence.Text,
                AudioPath = ResolveAssetPath(pack, sentence.AudioAssetId),
                Tokens = sentence.Tokens
                    .Select(token => new PinyinToken
                    {
                        Char = token.Char,
                        Pinyin = token.Pinyin,
                        IsTarget = targetChars.Contains(token.Char)
                    })
                    .ToList()
            })
            .ToList();

        return new LevelContent
        {
            PackId = pack.Manifest.PackId,
            LevelId = resolvedLevelId,
            Title = dto.Title,
            Subtitle = dto.Subtitle,
            IntroTitle = dto.Intro.Title,
            IntroFullText = dto.Intro.FullText,
            IntroFullAudioPath = ResolveAssetPath(pack, dto.Intro.FullAudioAssetId),
            IntroSentences = introSentences,
            Cards = cards
        };
    }

    private static string ResolveAssetPath(LoadedPack pack, string assetId)
    {
        if (!pack.Manifest.Assets.TryGetValue(assetId, out var asset))
        {
            throw new InvalidOperationException($"关卡引用了素材包中不存在的资产：{assetId}");
        }

        var path = Path.Combine(
            pack.RootPath,
            "assets",
            asset.File.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"素材文件缺失：{path}");
        }

        return path;
    }

    private sealed class LevelDto
    {
        public string LevelId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public IntroDto Intro { get; set; } = new();
        public List<CardDto> Cards { get; set; } = new();
    }

    private sealed class IntroDto
    {
        public string Title { get; set; } = string.Empty;
        public string FullText { get; set; } = string.Empty;
        public string FullAudioAssetId { get; set; } = string.Empty;
        public List<SentenceDto> Sentences { get; set; } = new();
    }

    private sealed class SentenceDto
    {
        public string Id { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public List<TokenDto> Tokens { get; set; } = new();
        public string AudioAssetId { get; set; } = string.Empty;
    }

    private sealed class CardDto
    {
        public string Id { get; set; } = string.Empty;
        public string Character { get; set; } = string.Empty;
        public string Pinyin { get; set; } = string.Empty;
        public string Word { get; set; } = string.Empty;
        public List<TokenDto> WordTokens { get; set; } = new();
        public int TargetIndex { get; set; }
        public string AudioAssetId { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public List<string> CharToPinyinOptions { get; set; } = new();
        public List<string> PinyinToCharOptions { get; set; } = new();
    }

    private sealed class TokenDto
    {
        public string Char { get; set; } = string.Empty;
        public string Pinyin { get; set; } = string.Empty;
    }
}
