using System.IO;

namespace PinYinLearn.Server.Studio;

public sealed class StudioOptions
{
    public const string DefaultPackIdValue = "50ae740b-a9c1-44b4-a629-792c55bda268";

    public string PythonPath { get; set; } =
        Environment.GetEnvironmentVariable("PYTHON_PATH") ?? "python";

    public string ToolsDirectory { get; set; } = string.Empty;
    public string DefaultPackId { get; set; } = DefaultPackIdValue;
    public int MaxSourceChars { get; set; } = 500;
    public int MinNewWords { get; set; } = 5;

    public bool UseMockAi { get; set; } =
        string.Equals(
            Environment.GetEnvironmentVariable("PINYIN_AI_MOCK"),
            "1",
            StringComparison.OrdinalIgnoreCase);

    public string KeyFile { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".pinyinlearn",
        "deepseek_api_key.txt");

    public bool AiConfigured =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY"))
        || File.Exists(KeyFile);

    public string SampleSource { get; set; } =
        "小鹿和小熊在森林里采蘑菇。小鹿看见红花，小熊看见大树。"
        + "他们坐在石头上休息，石头旁边有一条小河。天黑了，他们提着灯笼回家。";
}
