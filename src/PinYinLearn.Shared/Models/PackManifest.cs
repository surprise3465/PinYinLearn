namespace PinYinLearn.Shared.Models;

public sealed class PackManifest
{
    public int SchemaVersion { get; init; }
    public string PackId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public int Version { get; init; }
    public string Voice { get; init; } = string.Empty;
    public string Rate { get; init; } = string.Empty;
    public List<PackLevelRef> Levels { get; init; } = new();
    public Dictionary<string, PackAsset> Assets { get; init; } = new();
}

public sealed class PackLevelRef
{
    public string LevelId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public int Order { get; init; }
    public int CardCount { get; init; }
}

public sealed class PackAsset
{
    public string Kind { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
    public string Voice { get; init; } = string.Empty;
    public string Rate { get; init; } = string.Empty;
    public string File { get; init; } = string.Empty;
    public string Sha256 { get; init; } = string.Empty;
    public long Bytes { get; init; }
}

public sealed record LoadedPack(
    PackManifest Manifest,
    string LevelId,
    string RootPath,
    string Source);
