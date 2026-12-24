namespace Anela.Heblo.Application.Features.Photobank;

public sealed class AutoTagOptions
{
    public const string SectionName = "Photobank:AutoTag";

    public int BatchSize { get; init; } = 50;
    public int MaxPhotosPerRun { get; init; } = 5_000;
    public string Model { get; init; } = "claude-haiku-5-5";
    public int MaxTagsPerPhoto { get; init; } = 5;

    /// <summary>
    /// Output-token cap per LLM call. Must fit one {"id":N,"tags":[...]} entry per photo in the batch
    /// (roughly 50 tokens each); the default leaves ample headroom for BatchSize = 50.
    /// </summary>
    public int MaxOutputTokens { get; init; } = 8192;
}
