using System.Text.Json;
using PinYinLearn.Shared.Services;

namespace PinYinLearn.Child.Services;

/// <summary>
/// 儿童端运行路径。Android 的应用包内容不能直接当文件读取，
/// 因此内置素材包在首次启动时解压到应用私有目录。
/// </summary>
public static class ChildRuntime
{
    public static string Root => FileSystem.AppDataDirectory;

    public static string BundledPacksRoot => Path.Combine(Root, "bundled-packs");

    public static string CacheRoot => Path.Combine(Root, "packs-cache");

    public static string DatabasePath => Path.Combine(Root, "pinyinlearn.db");

    public static string DeviceId
    {
        get
        {
            var id = Preferences.Default.Get("device-id", string.Empty);
            if (string.IsNullOrWhiteSpace(id))
            {
                id = $"{DeviceInfo.Current.Model}-{Guid.NewGuid():N}".Replace(' ', '-');
                Preferences.Default.Set("device-id", id);
            }
            return id;
        }
    }

    public static PackEnvironment CreatePackEnvironment()
    {
        return new PackEnvironment(BundledPacksRoot, CacheRoot, ServerBaseUrl);
    }

    public static string ServerBaseUrl =>
        Preferences.Default.Get("server-url", "http://127.0.0.1:5088");

    public static async Task EnsureBundledPacksAsync()
    {
        Directory.CreateDirectory(BundledPacksRoot);

        string packId;
        int version;
        try
        {
            using var configStream = await FileSystem.OpenAppPackageFileAsync("packs/default-pack.json");
            using var config = await JsonDocument.ParseAsync(configStream);
            packId = config.RootElement.TryGetProperty("packId", out var idElement)
                ? idElement.GetString() ?? string.Empty
                : string.Empty;
            if (string.IsNullOrWhiteSpace(packId))
            {
                return;
            }

            using var packStream = await FileSystem.OpenAppPackageFileAsync($"packs/{packId}/pack.json");
            using var pack = await JsonDocument.ParseAsync(packStream);
            version = pack.RootElement.TryGetProperty("version", out var versionElement)
                ? versionElement.GetInt32()
                : 0;
        }
        catch (FileNotFoundException)
        {
            // 当前构建没有内置素材包：由家长端同步或 ADB 部署补齐。
            return;
        }

        // 按“包编号 + 版本号”判断是否需要重新解包，升级 APK 后能拿到新关卡与新音频。
        var marker = $"{packId}:{version}";
        var markerPath = Path.Combine(BundledPacksRoot, ".pack-version");
        if (File.Exists(markerPath)
            && File.ReadAllText(markerPath).Trim() == marker
            && File.Exists(Path.Combine(BundledPacksRoot, "default-pack.json")))
        {
            return;
        }

        if (Directory.Exists(BundledPacksRoot))
        {
            Directory.Delete(BundledPacksRoot, true);
        }
        Directory.CreateDirectory(BundledPacksRoot);

        try
        {
            using var listStream = await FileSystem.OpenAppPackageFileAsync("packs/filelist.txt");
            using var reader = new StreamReader(listStream);
            var content = await reader.ReadToEndAsync();
            var files = content.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var relative in files)
            {
                var target = Path.Combine(
                    BundledPacksRoot,
                    relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);

                using var source = await FileSystem.OpenAppPackageFileAsync($"packs/{relative}");
                await using var destination = File.Create(target);
                await source.CopyToAsync(destination);
            }

            await File.WriteAllTextAsync(markerPath, marker);
        }
        catch (FileNotFoundException)
        {
            // 内置包不完整时保留空目录，等待家长端同步。
        }
    }
}
