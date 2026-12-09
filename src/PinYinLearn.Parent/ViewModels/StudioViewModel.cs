using System.Collections.ObjectModel;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PinYinLearn.Parent.ViewModels;

public partial class StudioViewModel : ObservableObject
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(20) };

    public ObservableCollection<SentenceSlot> Sentences { get; } = new()
    {
        new SentenceSlot(1), new SentenceSlot(2), new SentenceSlot(3), new SentenceSlot(4)
    };
    public ObservableCollection<DraftCardItem> DraftCards { get; } = new();
    public ObservableCollection<DraftSentenceItem> DraftSentences { get; } = new();

    [ObservableProperty] private string sourceText = string.Empty;
    [ObservableProperty] private string charCountText = "0 / 500";
    [ObservableProperty] private string analysisText = "输入素材后点“检查素材”，确认新词与长度。";
    [ObservableProperty] private bool analysisOk;
    [ObservableProperty] private string newWordsText = string.Empty;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = string.Empty;
    [ObservableProperty] private bool statusOk;

    [ObservableProperty] private bool hasDraft;
    [ObservableProperty] private string draftTitle = string.Empty;
    [ObservableProperty] private string draftSubtitle = string.Empty;
    [ObservableProperty] private string newCountText = string.Empty;
    [ObservableProperty] private string reuseCountText = string.Empty;

    private bool _canGenerate;
    private string? _jobId;
    private int _maxChars = 500;

    public StudioViewModel(string serverUrl)
    {
        ServerUrl = serverUrl.TrimEnd('/');
    }

    public string ServerUrl { get; }

    public async Task InitializeAsync()
    {
        try
        {
            var config = await GetJsonAsync("/api/studio/config");
            if (config is not null)
            {
                if (config.Value.TryGetProperty("maxSourceChars", out var maxChars))
                {
                    _maxChars = maxChars.GetInt32();
                }
                if (config.Value.TryGetProperty("sampleSource", out var sample))
                {
                    Sample = sample.GetString() ?? string.Empty;
                }
                if (config.Value.TryGetProperty("packVersion", out var version))
                {
                    PackVersion = version.GetInt32();
                }
                AiReady = config.Value.TryGetProperty("aiConfigured", out var ai) && ai.GetBoolean();
                MockMode = config.Value.TryGetProperty("mock", out var mock) && mock.GetBoolean();
            }
        }
        catch (Exception)
        {
            AiReady = false;
        }
    }

    public string Sample { get; private set; } = string.Empty;
    public int PackVersion { get; private set; }
    public bool AiReady { get; private set; }
    public bool MockMode { get; private set; }

    public void LoadSample()
    {
        if (!string.IsNullOrWhiteSpace(Sample))
        {
            SourceText = Sample;
            _ = AnalyzeAsync();
        }
    }

    partial void OnSourceTextChanged(string value)
    {
        var count = value.Replace(" ", string.Empty).Replace("\n", string.Empty).Length;
        CharCountText = $"{count} / {_maxChars}";

        // 素材变动后，旧草稿视为过期。
        HasDraft = false;
    }

    [RelayCommand]
    private async Task AnalyzeAsync()
    {
        if (string.IsNullOrWhiteSpace(SourceText))
        {
            AnalysisOk = false;
            AnalysisText = "请先输入一段故事素材。";
            _canGenerate = false;
            return;
        }

        try
        {
            var result = await PostJsonAsync("/api/studio/analyze", new { sourceText = SourceText });
            if (result is null)
            {
                AnalysisOk = false;
                AnalysisText = "无法连接家长端服务。";
                _canGenerate = false;
                return;
            }

            var ok = result.Value.TryGetProperty("ok", out var okElement) && okElement.GetBoolean();
            if (!ok)
            {
                AnalysisOk = false;
                AnalysisText = result.Value.TryGetProperty("error", out var error)
                    ? error.GetString() ?? "素材检查失败。"
                    : "素材检查失败。";
                _canGenerate = false;
                return;
            }

            AnalysisOk = result.Value.TryGetProperty("canGenerate", out var can) && can.GetBoolean();
            AnalysisText = result.Value.TryGetProperty("message", out var message)
                ? message.GetString() ?? string.Empty
                : string.Empty;
            _canGenerate = AnalysisOk;

            if (result.Value.TryGetProperty("newWords", out var words))
            {
                var list = words.EnumerateArray().Select(item => item.GetString()).Where(item => item is not null);
                NewWordsText = string.Join(" · ", list);
            }
        }
        catch (Exception error)
        {
            AnalysisOk = false;
            AnalysisText = $"素材检查失败：{error.Message}";
            _canGenerate = false;
        }
    }

    [RelayCommand]
    private async Task GenerateStoryAsync()
    {
        if (!AiReady && !MockMode)
        {
            SetStatus("AI 未配置，暂时不能生成故事。", false);
            return;
        }

        IsBusy = true;
        SetStatus("AI 正在写 4 句故事……", true);
        try
        {
            var result = await PostJsonAsync("/api/studio/story", new { sourceText = SourceText, theme = string.Empty });
            if (result is null)
            {
                SetStatus("无法连接家长端服务。", false);
                return;
            }

            if (result.Value.TryGetProperty("sentences", out var sentences) && sentences.GetArrayLength() == 4)
            {
                for (var i = 0; i < 4; i++)
                {
                    Sentences[i].Text = sentences[i].GetString() ?? string.Empty;
                }
                SetStatus("AI 已写好 4 句故事，可以直接修改或生成草稿。", true);
            }
            else
            {
                SetStatus("AI 没有返回 4 句故事，请重试。", false);
            }
        }
        catch (Exception error)
        {
            SetStatus(error.Message, false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task GenerateDraftAsync()
    {
        if (!_canGenerate)
        {
            SetStatus("素材还没有通过检查。", false);
            return;
        }

        var sentences = Sentences.Select(item => item.Text.Trim()).ToList();
        if (sentences.Any(string.IsNullOrWhiteSpace))
        {
            SetStatus("请先把 4 句故事写完整。", false);
            return;
        }

        IsBusy = true;
        HasDraft = false;
        SetStatus("正在生成：AI 选题 → 校验 → 拼音 → 音频，请稍候……", true);
        try
        {
            var created = await PostJsonAsync("/api/studio/drafts", new
            {
                sourceText = SourceText,
                sentences,
                theme = string.Empty
            });
            if (created is null || !created.Value.TryGetProperty("jobId", out var jobIdElement))
            {
                SetStatus("无法创建生成任务。", false);
                return;
            }

            _jobId = jobIdElement.GetString();
            for (var attempt = 0; attempt < 240; attempt++)
            {
                await Task.Delay(1000);
                var job = await GetJsonAsync($"/api/studio/jobs/{_jobId}");
                if (job is null)
                {
                    continue;
                }

                var status = job.Value.TryGetProperty("status", out var statusElement)
                    ? statusElement.GetString()
                    : string.Empty;
                if (status == "draft_ready")
                {
                    RenderDraft(job.Value);
                    SetStatus("草稿已生成。请检查故事、目标字与拼音，再决定是否发布。", true);
                    return;
                }
                if (status == "failed")
                {
                    var message = job.Value.TryGetProperty("error", out var error)
                        ? error.GetString()
                        : "生成失败。";
                    SetStatus(message ?? "生成失败。", false);
                    return;
                }
            }

            SetStatus("生成超时，请稍后重试。", false);
        }
        catch (Exception error)
        {
            SetStatus(error.Message, false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task PublishAsync()
    {
        if (string.IsNullOrWhiteSpace(_jobId) || !HasDraft)
        {
            return;
        }

        var confirm = MessageBox.Show(
            "发布会把当前草稿追加到默认素材包，确定继续吗？",
            "确认发布",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await PostJsonAsync($"/api/studio/jobs/{_jobId}/publish", new { });
            if (result is not null
                && result.Value.TryGetProperty("ok", out var ok)
                && ok.GetBoolean())
            {
                var version = result.Value.TryGetProperty("packVersion", out var versionElement)
                    ? versionElement.GetInt32()
                    : 0;
                var count = result.Value.TryGetProperty("packLevelCount", out var countElement)
                    ? countElement.GetInt32()
                    : 0;
                SetStatus($"已发布。默认包升级到版本 {version}，共 {count} 关。重启家长端即可在关卡管理里看到新关卡。", true);
                HasDraft = false;
            }
            else
            {
                SetStatus("发布失败。", false);
            }
        }
        catch (Exception error)
        {
            SetStatus(error.Message, false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RenderDraft(JsonElement job)
    {
        if (!job.TryGetProperty("result", out var result))
        {
            return;
        }

        DraftTitle = result.TryGetProperty("title", out var title) ? title.GetString() ?? string.Empty : string.Empty;
        DraftSubtitle = result.TryGetProperty("subtitle", out var subtitle) ? subtitle.GetString() ?? string.Empty : string.Empty;

        DraftSentences.Clear();
        if (result.TryGetProperty("sentences", out var sentences))
        {
            var index = 1;
            foreach (var sentence in sentences.EnumerateArray())
            {
                DraftSentences.Add(new DraftSentenceItem(index++, sentence.GetString() ?? string.Empty));
            }
        }

        DraftCards.Clear();
        if (result.TryGetProperty("cards", out var cards))
        {
            foreach (var card in cards.EnumerateArray())
            {
                var tag = card.TryGetProperty("wordTag", out var tagElement) ? tagElement.GetString() : "supplement";
                DraftCards.Add(new DraftCardItem
                {
                    Character = card.TryGetProperty("character", out var character) ? character.GetString() ?? string.Empty : string.Empty,
                    Pinyin = card.TryGetProperty("pinyin", out var pinyin) ? pinyin.GetString() ?? string.Empty : string.Empty,
                    Word = card.TryGetProperty("word", out var word) ? word.GetString() ?? string.Empty : string.Empty,
                    Category = card.TryGetProperty("category", out var category) ? category.GetString() ?? string.Empty : string.Empty,
                    TagText = tag switch
                    {
                        "new" => "新词",
                        "reused" => "复用",
                        _ => "补充"
                    }
                });
            }
        }

        if (result.TryGetProperty("stats", out var stats))
        {
            var newCount = stats.TryGetProperty("selectedNewWordCount", out var newElement) ? newElement.GetInt32() : 0;
            var reuseCount = stats.TryGetProperty("reusedWordCount", out var reuseElement) ? reuseElement.GetInt32() : 0;
            NewCountText = $"新词 {newCount} 个";
            ReuseCountText = $"复用 {reuseCount} 个";
        }

        HasDraft = DraftCards.Count > 0;
    }

    private void SetStatus(string message, bool ok)
    {
        StatusText = message;
        StatusOk = ok;
    }

    private async Task<JsonElement?> GetJsonAsync(string path)
    {
        using var response = await _http.GetAsync($"{ServerUrl}{path}");
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private async Task<JsonElement?> PostJsonAsync(string path, object payload)
    {
        using var response = await _http.PostAsJsonAsync($"{ServerUrl}{path}", payload);
        var text = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}

public partial class SentenceSlot : ObservableObject
{
    public SentenceSlot(int index)
    {
        Index = index;
    }

    public int Index { get; }
    public string Header => $"第 {Index} 句";

    [ObservableProperty]
    private string text = string.Empty;
}

public sealed class DraftSentenceItem
{
    public DraftSentenceItem(int index, string text)
    {
        Index = index;
        Text = text;
    }

    public int Index { get; }
    public string Text { get; }
}

public sealed class DraftCardItem
{
    public string Character { get; init; } = string.Empty;
    public string Pinyin { get; init; } = string.Empty;
    public string Word { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string TagText { get; init; } = string.Empty;
}
