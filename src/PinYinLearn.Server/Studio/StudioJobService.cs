using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PinYinLearn.Server.Studio;

public sealed class StudioJobService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Regex AssetIdPattern = new("^aud_[a-f0-9]{16}$", RegexOptions.Compiled);
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly StudioOptions _options;
    private readonly ILogger<StudioJobService> _logger;
    private readonly string _toolsRoot;
    private readonly string _packsRoot;
    private readonly string _assetsRoot;
    private readonly string _jobsRoot;
    private readonly string _packDir;
    private readonly ConcurrentDictionary<string, StudioJob> _jobs = new();

    public StudioJobService(
        IHostEnvironment environment,
        IConfiguration configuration,
        ILogger<StudioJobService> logger)
    {
        _logger = logger;
        _options = new StudioOptions();
        configuration.GetSection("Studio").Bind(_options);

        var contentRoot = environment.ContentRootPath;
        _toolsRoot = string.IsNullOrWhiteSpace(_options.ToolsDirectory)
            ? Path.GetFullPath(Path.Combine(contentRoot, "..", "..", "tools"))
            : Path.GetFullPath(_options.ToolsDirectory);
        _packsRoot = Path.Combine(contentRoot, "Content", "packs");
        _assetsRoot = Path.Combine(contentRoot, "Content", "assets", "audio");
        _jobsRoot = Path.Combine(contentRoot, "Content", "_studio", "jobs");
        _packDir = Path.Combine(_packsRoot, _options.DefaultPackId);

        Directory.CreateDirectory(_jobsRoot);
    }

    public StudioOptions Options => _options;

    public object GetConfig()
    {
        var levelCount = 0;
        var version = 0;
        var manifestPath = Path.Combine(_packDir, "pack.json");
        try
        {
            if (File.Exists(manifestPath))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
                var root = document.RootElement;
                version = root.TryGetProperty("version", out var versionElement) ? versionElement.GetInt32() : 0;
                levelCount = root.TryGetProperty("levels", out var levels) ? levels.GetArrayLength() : 0;
            }
        }
        catch (JsonException)
        {
            // The config endpoint should still load; pack errors are surfaced during generation.
        }

        return new
        {
            aiConfigured = _options.AiConfigured,
            mock = _options.UseMockAi,
            maxSourceChars = _options.MaxSourceChars,
            minNewWords = _options.MinNewWords,
            defaultPackId = _options.DefaultPackId,
            packVersion = version,
            packLevelCount = levelCount,
            sampleSource = _options.SampleSource
        };
    }

    public async Task<string> AnalyzeAsync(string sourceText, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sourceText))
        {
            throw new StudioException("请先输入故事素材。", "SOURCE_EMPTY");
        }

        var textFile = await WriteTempTextAsync(sourceText, cancellationToken);
        try
        {
            var result = await RunPythonAsync(
                new[]
                {
                    "analyze",
                    "--text-file", textFile,
                    "--pack-dir", _packDir,
                    "--max-chars", _options.MaxSourceChars.ToString(),
                    "--min-new-words", _options.MinNewWords.ToString()
                },
                TimeSpan.FromMinutes(2),
                cancellationToken);
            return ExtractJson(result.Stdout, result.Stderr, result.ExitCode);
        }
        finally
        {
            File.Delete(textFile);
        }
    }

    public async Task<string> GenerateStoryAsync(StoryRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.SourceText))
        {
            throw new StudioException("请先输入故事素材。", "SOURCE_EMPTY");
        }

        var textFile = await WriteTempTextAsync(request.SourceText, cancellationToken);
        try
        {
            var arguments = new List<string>
            {
                "story",
                "--text-file", textFile,
                "--theme", request.Theme ?? string.Empty
            };
            if (_options.UseMockAi)
            {
                arguments.Add("--mock");
            }

            var result = await RunPythonAsync(arguments, TimeSpan.FromMinutes(3), cancellationToken);
            return ExtractJson(result.Stdout, result.Stderr, result.ExitCode);
        }
        finally
        {
            File.Delete(textFile);
        }
    }

    public StudioJob StartDraft(DraftRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.SourceText))
        {
            throw new StudioException("请先输入故事素材。", "SOURCE_EMPTY");
        }
        if (request.Sentences.Count != 4 || request.Sentences.Any(string.IsNullOrWhiteSpace))
        {
            throw new StudioException("故事必须恰好 4 句，且每句不能为空。", "SENTENCE_INVALID");
        }

        var jobId = Guid.NewGuid().ToString();
        var jobDirectory = Path.Combine(_jobsRoot, jobId);
        var stagingDirectory = Path.Combine(jobDirectory, "staging");
        var jobFile = Path.Combine(jobDirectory, "job.json");
        Directory.CreateDirectory(stagingDirectory);

        var payload = new
        {
            jobId,
            sourceText = request.SourceText,
            sentences = request.Sentences,
            theme = request.Theme ?? string.Empty,
            packDir = _packDir,
            stagingDir = stagingDirectory,
            assetsDir = _assetsRoot,
            mock = _options.UseMockAi
        };
        File.WriteAllText(jobFile, JsonSerializer.Serialize(payload, JsonOptions), Utf8NoBom);

        var job = new StudioJob
        {
            Id = jobId,
            Status = "queued",
            SourceText = request.SourceText,
            Sentences = request.Sentences,
            Theme = request.Theme ?? string.Empty,
            StagingDirectory = stagingDirectory,
            JobFile = jobFile
        };
        _jobs[jobId] = job;
        _ = Task.Run(() => RunDraftAsync(job));
        return job;
    }

    public StudioJob GetJob(string jobId)
    {
        return _jobs.TryGetValue(jobId, out var job)
            ? job
            : throw new StudioException("找不到该生成任务。", "JOB_NOT_FOUND");
    }

    public async Task<StudioJob> PublishAsync(string jobId)
    {
        var job = GetJob(jobId);
        if (job.Status != "draft_ready")
        {
            throw new StudioException("草稿还未就绪，不能发布。", "JOB_NOT_READY");
        }

        job.Status = "publishing";
        job.Error = null;
        job.ErrorCode = null;
        try
        {
            var result = await RunPythonAsync(
                new[] { "publish", "--job-file", job.JobFile },
                TimeSpan.FromMinutes(2),
                CancellationToken.None);
            var json = ExtractJson(result.Stdout, result.Stderr, result.ExitCode);
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
            {
                var error = document.RootElement.TryGetProperty("error", out var errorElement)
                    ? errorElement.GetString()
                    : "发布失败。";
                throw new StudioException(error ?? "发布失败。", "PUBLISH_FAILED");
            }

            job.Result = document.RootElement.Clone();
            job.Status = "published";
            job.CompletedAt = DateTime.Now;
            return job;
        }
        catch (Exception error)
        {
            job.Status = "failed";
            job.ErrorCode = error is StudioException studioException ? studioException.Code : "PUBLISH_FAILED";
            job.Error = error.Message;
            throw;
        }
    }

    public string? GetAudioPath(string jobId, string assetId)
    {
        if (!AssetIdPattern.IsMatch(assetId))
        {
            return null;
        }

        var job = GetJob(jobId);
        var staged = Path.Combine(job.StagingDirectory, "audio", $"{assetId}.wav");
        if (File.Exists(staged))
        {
            return staged;
        }

        var shared = Path.Combine(_assetsRoot, $"{assetId}.wav");
        return File.Exists(shared) ? shared : null;
    }

    public object ToResponse(StudioJob job)
    {
        return new
        {
            ok = true,
            jobId = job.Id,
            status = job.Status,
            createdAt = job.CreatedAt,
            completedAt = job.CompletedAt,
            sentenceCount = job.Sentences.Count,
            errorCode = job.ErrorCode,
            error = job.Error,
            result = job.Result
        };
    }

    private async Task RunDraftAsync(StudioJob job)
    {
        try
        {
            job.Status = "generating";
            var result = await RunPythonAsync(
                new[] { "draft", "--job-file", job.JobFile },
                TimeSpan.FromMinutes(15),
                CancellationToken.None);
            var json = ExtractJson(result.Stdout, result.Stderr, result.ExitCode);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var ok = root.TryGetProperty("ok", out var okElement) && okElement.GetBoolean();
            job.Result = root.Clone();
            job.CompletedAt = DateTime.Now;
            if (ok)
            {
                job.Status = "draft_ready";
                job.Error = null;
                job.ErrorCode = null;
            }
            else
            {
                job.Status = "failed";
                job.ErrorCode = root.TryGetProperty("code", out var codeElement)
                    ? codeElement.GetString()
                    : "DRAFT_FAILED";
                job.Error = root.TryGetProperty("error", out var errorElement)
                    ? errorElement.GetString()
                    : "生成失败。";
            }
        }
        catch (Exception error)
        {
            _logger.LogError(error, "Studio draft job failed: {JobId}", job.Id);
            job.Status = "failed";
            job.CompletedAt = DateTime.Now;
            job.ErrorCode = error is StudioException studioException ? studioException.Code : "DRAFT_FAILED";
            job.Error = error.Message;
        }
    }

    private async Task<string> WriteTempTextAsync(string text, CancellationToken cancellationToken)
    {
        var path = Path.Combine(_jobsRoot, $"_input_{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(path, text, Utf8NoBom, cancellationToken);
        return path;
    }

    private async Task<(string Stdout, string Stderr, int ExitCode)> RunPythonAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var script = Path.Combine(_toolsRoot, "studio_cli.py");
        if (!File.Exists(script))
        {
            throw new StudioException($"找不到 Python 生成脚本：{script}", "PYTHON_SCRIPT_MISSING");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = _options.PythonPath,
            WorkingDirectory = _toolsRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(script);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        startInfo.Environment["PYTHONIOENCODING"] = "utf-8";
        if (_options.UseMockAi)
        {
            startInfo.Environment["PINYIN_AI_MOCK"] = "1";
        }
        else
        {
            startInfo.Environment.Remove("PINYIN_AI_MOCK");
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new StudioException("无法启动 Python 生成进程。", "PYTHON_START_FAILED");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            throw new StudioException("生成超时，请缩短素材后重试。", "TIMEOUT");
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        if (stderr.Length > 0)
        {
            _logger.LogInformation("Studio python stderr: {Stderr}", stderr);
        }

        return (stdout, stderr, process.ExitCode);
    }

    private static string ExtractJson(string stdout, string stderr, int exitCode)
    {
        var text = stdout.Trim();
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            var detail = string.IsNullOrWhiteSpace(stderr) ? text : stderr.Trim();
            throw new StudioException(
                string.IsNullOrWhiteSpace(detail) ? "Python 生成进程没有返回结果。" : detail,
                "PYTHON_NO_RESULT");
        }

        var json = text[start..(end + 1)];
        try
        {
            using var _ = JsonDocument.Parse(json);
        }
        catch (JsonException error)
        {
            throw new StudioException($"Python 返回内容不是合法 JSON：{error.Message}", "PYTHON_BAD_JSON");
        }

        return json;
    }
}
