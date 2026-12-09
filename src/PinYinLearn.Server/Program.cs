using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using PinYinLearn.Server.Studio;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5088");
builder.Services.AddSingleton<StudioJobService>();
builder.Services.AddSingleton<ChildProgressStore>();

var app = builder.Build();

var contentRoot = Path.Combine(app.Environment.ContentRootPath, "Content");
var packsRoot = Path.Combine(contentRoot, "packs");
var assetsRoot = Path.Combine(contentRoot, "assets");

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(assetsRoot),
    RequestPath = "/assets"
});

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", time = DateTimeOffset.Now }));

app.MapGet("/api/packs", () =>
{
    if (!Directory.Exists(packsRoot))
    {
        return Results.Ok(Array.Empty<PackSummary>());
    }

    var summaries = new List<PackSummary>();
    foreach (var packDirectory in Directory.EnumerateDirectories(packsRoot))
    {
        var manifestPath = Path.Combine(packDirectory, "pack.json");
        if (!File.Exists(manifestPath))
        {
            continue;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var manifest = document.RootElement;
            summaries.Add(new PackSummary(
                manifest.GetProperty("packId").GetString() ?? string.Empty,
                manifest.GetProperty("name").GetString() ?? string.Empty,
                manifest.TryGetProperty("description", out var description) ? description.GetString() ?? string.Empty : string.Empty,
                manifest.TryGetProperty("version", out var version) ? version.GetInt32() : 0,
                manifest.TryGetProperty("levels", out var levels) ? levels.GetArrayLength() : 0));
        }
        catch (JsonException)
        {
            // Skip malformed pack manifests so one bad pack cannot break the list.
        }
    }

    return Results.Ok(summaries.OrderBy(summary => summary.Name));
});

app.MapGet("/api/packs/{packId}", (string packId) =>
{
    if (!Guid.TryParse(packId, out _))
    {
        return Results.BadRequest(new { error = "packId 必须是 UUID。" });
    }

    var manifestPath = Path.Combine(packsRoot, packId, "pack.json");
    return File.Exists(manifestPath)
        ? Results.Text(File.ReadAllText(manifestPath), "application/json; charset=utf-8")
        : Results.NotFound();
});

app.MapGet("/api/packs/{packId}/levels/{levelId}", (string packId, string levelId) =>
{
    if (!Guid.TryParse(packId, out _) || !Guid.TryParse(levelId, out _))
    {
        return Results.BadRequest(new { error = "packId 和 levelId 必须是 UUID。" });
    }

    var levelPath = Path.Combine(packsRoot, packId, "levels", $"{levelId}.json");
    return File.Exists(levelPath)
        ? Results.Text(File.ReadAllText(levelPath), "application/json; charset=utf-8")
        : Results.NotFound();
});

app.MapGet("/studio", () => Results.Redirect("/studio/index.html"));

app.MapPost("/api/child/progress", (ChildProgressReport report, ChildProgressStore store) =>
{
    try
    {
        return Results.Ok(store.Save(report));
    }
    catch (StudioException error)
    {
        return StudioError(error);
    }
});

app.MapGet("/api/child/devices", (ChildProgressStore store) => Results.Ok(store.List()));

app.MapGet("/api/studio/config", (StudioJobService studio) => Results.Ok(studio.GetConfig()));

app.MapPost("/api/studio/analyze", async (
    AnalyzeRequest request,
    StudioJobService studio,
    CancellationToken cancellationToken) =>
{
    try
    {
        var json = await studio.AnalyzeAsync(request.SourceText, cancellationToken);
        return Results.Text(json, "application/json; charset=utf-8");
    }
    catch (StudioException error)
    {
        return StudioError(error);
    }
});

app.MapPost("/api/studio/story", async (
    StoryRequest request,
    StudioJobService studio,
    CancellationToken cancellationToken) =>
{
    try
    {
        var json = await studio.GenerateStoryAsync(request, cancellationToken);
        return Results.Text(json, "application/json; charset=utf-8");
    }
    catch (StudioException error)
    {
        return StudioError(error);
    }
});

app.MapPost("/api/studio/drafts", (DraftRequest request, StudioJobService studio) =>
{
    try
    {
        var job = studio.StartDraft(request);
        return Results.Ok(studio.ToResponse(job));
    }
    catch (StudioException error)
    {
        return StudioError(error);
    }
});

app.MapGet("/api/studio/jobs/{jobId}", (string jobId, StudioJobService studio) =>
{
    try
    {
        return Results.Ok(studio.ToResponse(studio.GetJob(jobId)));
    }
    catch (StudioException error)
    {
        return StudioError(error);
    }
});

app.MapPost("/api/studio/jobs/{jobId}/publish", async (string jobId, StudioJobService studio) =>
{
    try
    {
        var job = await studio.PublishAsync(jobId);
        return Results.Ok(studio.ToResponse(job));
    }
    catch (StudioException error)
    {
        return StudioError(error);
    }
});

app.MapGet("/api/studio/jobs/{jobId}/audio/{assetId}", (string jobId, string assetId, StudioJobService studio) =>
{
    try
    {
        var path = studio.GetAudioPath(jobId, assetId);
        return path is null ? Results.NotFound() : Results.File(path, "audio/wav");
    }
    catch (StudioException error)
    {
        return StudioError(error);
    }
});

app.Logger.LogInformation("素材包目录：{PackRoot}", packsRoot);
app.Logger.LogInformation("素材资源目录：{AssetsRoot}", assetsRoot);
app.Run();

static IResult StudioError(StudioException error)
{
    var statusCode = error.Code == "JOB_NOT_FOUND"
        ? StatusCodes.Status404NotFound
        : StatusCodes.Status400BadRequest;
    return Results.Json(
        new { ok = false, code = error.Code, error = error.Message },
        statusCode: statusCode);
}

internal sealed record PackSummary(
    string PackId,
    string Name,
    string Description,
    int Version,
    int LevelCount);
