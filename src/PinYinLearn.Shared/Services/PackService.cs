using System.IO;
using System.Net.Http;
using System.Text.Json;
using PinYinLearn.Shared.Models;

namespace PinYinLearn.Shared.Services;

public sealed class PackService : IDisposable
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly HttpClient _http;
    private readonly string _bundledRoot;
    private readonly string _cacheRoot;
    private readonly DefaultPackConfig _defaults;

    public PackService(PackEnvironment? environment = null)
    {
        environment ??= PackEnvironment.CreateDefault();
        _bundledRoot = environment.BundledPacksRoot;
        _cacheRoot = environment.CacheRoot;

        var configPath = Path.Combine(_bundledRoot, "default-pack.json");
        if (!File.Exists(configPath))
        {
            throw new FileNotFoundException($"找不到客户端默认素材包配置：{configPath}");
        }

        _defaults = JsonSerializer.Deserialize<DefaultPackConfig>(
                        File.ReadAllText(configPath), ReadOptions)
                    ?? throw new InvalidOperationException("默认素材包配置格式不正确。");

        if (!string.IsNullOrWhiteSpace(environment.ServerUrl))
        {
            _defaults.ServerUrl = environment.ServerUrl;
        }

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
    }

    public string ServerUrl => _defaults.ServerUrl.TrimEnd('/');
    public string DefaultPackId => _defaults.PackId;
    public string DefaultLevelId => _defaults.LevelId;
    public string SyncStatus { get; private set; } = "尚未同步。";
    public event EventHandler? SyncStatusChanged;

    public LoadedPack LoadLocalPack()
    {
        var bundled = LoadPack(_bundledRoot, DefaultPackId, "内置离线包");
        if (bundled is null || !IsComplete(bundled))
        {
            throw new InvalidOperationException("客户端内置素材包缺失或不完整，请重新安装客户端。");
        }

        var cached = LoadPack(_cacheRoot, DefaultPackId, "本地缓存");
        if (cached is not null && IsComplete(cached)
            && cached.Manifest.Version > bundled.Manifest.Version)
        {
            SetSyncStatus("使用本地缓存素材包。");
            return cached;
        }

        SetSyncStatus("使用内置离线素材包。");
        return bundled;
    }

    public async Task SyncAsync()
    {
        try
        {
            var remote = await FetchManifestAsync(DefaultPackId);
            var cached = LoadPack(_cacheRoot, DefaultPackId, "本地缓存");
            var hasCompleteCache = cached is not null && IsComplete(cached);

            if (!hasCompleteCache || remote.Version > cached!.Manifest.Version)
            {
                await DownloadPackAsync(remote);
                var updated = LoadPack(_cacheRoot, DefaultPackId, "本地缓存（来自服务端）");
                SetSyncStatus(updated is not null && IsComplete(updated)
                    ? "已连接服务端，素材包已更新，下次启动生效。"
                    : "服务端素材包下载不完整，继续使用本地素材包。");
                return;
            }

            SetSyncStatus("已连接服务端，本地素材包已是最新。");
        }
        catch (Exception)
        {
            SetSyncStatus("服务端未连接，继续使用本地素材包。");
        }
    }

    private void SetSyncStatus(string status)
    {
        SyncStatus = status;
        SyncStatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task<PackManifest> FetchManifestAsync(string packId)
    {
        var listJson = await _http.GetStringAsync($"{ServerUrl}/api/packs");
        var summaries = JsonSerializer.Deserialize<List<PackSummaryDto>>(listJson, ReadOptions)
                        ?? new List<PackSummaryDto>();
        if (!summaries.Any(summary => string.Equals(summary.PackId, packId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"服务端没有编号为 {packId} 的素材包。");
        }

        var manifestJson = await _http.GetStringAsync($"{ServerUrl}/api/packs/{packId}");
        var manifest = JsonSerializer.Deserialize<PackManifest>(manifestJson, ReadOptions)
                       ?? throw new InvalidOperationException("服务端素材包清单格式不正确。");
        if (!string.Equals(manifest.PackId, packId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("服务端返回的素材包编号与请求不一致。");
        }

        return manifest;
    }

    private async Task DownloadPackAsync(PackManifest remote)
    {
        var packRoot = Path.Combine(_cacheRoot, remote.PackId);
        var levelsRoot = Path.Combine(packRoot, "levels");
        var assetsRoot = Path.Combine(packRoot, "assets");
        Directory.CreateDirectory(levelsRoot);
        Directory.CreateDirectory(assetsRoot);

        foreach (var level in remote.Levels)
        {
            var levelJson = await _http.GetStringAsync(
                $"{ServerUrl}/api/packs/{remote.PackId}/levels/{level.LevelId}");
            var levelPath = Path.Combine(levelsRoot, $"{level.LevelId}.json");
            await File.WriteAllTextAsync(levelPath, levelJson);
        }

        foreach (var asset in remote.Assets.Values)
        {
            var targetPath = SafeCombine(assetsRoot, asset.File);
            if (File.Exists(targetPath) && new FileInfo(targetPath).Length == asset.Bytes)
            {
                continue;
            }

            var bytes = await _http.GetByteArrayAsync($"{ServerUrl}/assets/{asset.File}");
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            await File.WriteAllBytesAsync(targetPath, bytes);
        }

        // 清单最后落盘，避免中断后把半包当成完整包。
        await File.WriteAllTextAsync(
            Path.Combine(packRoot, "pack.json"),
            JsonSerializer.Serialize(remote, WriteOptions));
    }

    private LoadedPack? LoadPack(string rootBase, string packId, string source)
    {
        var packRoot = Path.Combine(rootBase, packId);
        var manifestPath = Path.Combine(packRoot, "pack.json");
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        var manifest = JsonSerializer.Deserialize<PackManifest>(
            File.ReadAllText(manifestPath), ReadOptions);
        if (manifest is null
            || !string.Equals(manifest.PackId, packId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var level = manifest.Levels.FirstOrDefault(item => item.LevelId == DefaultLevelId)
                    ?? manifest.Levels.OrderBy(item => item.Order).FirstOrDefault();
        if (level is null)
        {
            return null;
        }

        return new LoadedPack(manifest, level.LevelId, packRoot, source);
    }

    private static bool IsComplete(LoadedPack pack)
    {
        foreach (var level in pack.Manifest.Levels)
        {
            var levelPath = Path.Combine(pack.RootPath, "levels", $"{level.LevelId}.json");
            if (!File.Exists(levelPath))
            {
                return false;
            }
        }

        foreach (var asset in pack.Manifest.Assets.Values)
        {
            var assetPath = SafeCombine(Path.Combine(pack.RootPath, "assets"), asset.File);
            if (!File.Exists(assetPath))
            {
                return false;
            }

            if (asset.Bytes > 0 && new FileInfo(assetPath).Length != asset.Bytes)
            {
                return false;
            }
        }

        return true;
    }

    private static string SafeCombine(string root, string relativePath)
    {
        var fullRoot = Path.GetFullPath(root);
        var combined = Path.GetFullPath(
            Path.Combine(fullRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!combined.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"素材包文件路径不合法：{relativePath}");
        }

        return combined;
    }

    public void Dispose()
    {
        _http.Dispose();
    }

    private sealed class DefaultPackConfig
    {
        public string ServerUrl { get; set; } = "http://127.0.0.1:5088";
        public string PackId { get; set; } = string.Empty;
        public string LevelId { get; set; } = string.Empty;
    }

    private sealed class PackSummaryDto
    {
        public string PackId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int Version { get; set; }
    }
}

public sealed record PackEnvironment(string BundledPacksRoot, string CacheRoot, string? ServerUrl = null)
{
    public static PackEnvironment CreateDefault()
    {
        return new PackEnvironment(
            Path.Combine(AppContext.BaseDirectory, "Assets", "Packs"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PinYinLearn",
                "Packs"));
    }
}
