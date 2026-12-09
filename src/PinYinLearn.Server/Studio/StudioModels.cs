using System.Text.Json;

namespace PinYinLearn.Server.Studio;

public sealed record AnalyzeRequest(string SourceText);
public sealed record StoryRequest(string SourceText, string? Theme);
public sealed record DraftRequest(string SourceText, List<string> Sentences, string? Theme);

public sealed class StudioJob
{
    public string Id { get; init; } = string.Empty;
    public string Status { get; set; } = "queued";
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    public DateTime? CompletedAt { get; set; }
    public string SourceText { get; init; } = string.Empty;
    public List<string> Sentences { get; init; } = new();
    public string Theme { get; init; } = string.Empty;
    public string StagingDirectory { get; init; } = string.Empty;
    public string JobFile { get; init; } = string.Empty;
    public JsonElement? Result { get; set; }
    public string? ErrorCode { get; set; }
    public string? Error { get; set; }
}

public sealed class StudioException : Exception
{
    public StudioException(string message, string code = "STUDIO_ERROR") : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}
