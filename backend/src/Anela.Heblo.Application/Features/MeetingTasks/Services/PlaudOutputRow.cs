namespace Anela.Heblo.Application.Features.MeetingTasks.Services;

public class PlaudOutputRow
{
    public int LineNo { get; set; }
    public string IdRaw { get; set; } = string.Empty;
    public string? IdParsed { get; set; }
    public string IdShape { get; set; } = string.Empty;

    /// <summary>Never the name: <c>name(len=N)#&lt;first 6 hex of SHA-256&gt;</c>.</summary>
    public string? NameMasked { get; set; }
    public string? Date { get; set; }
    public string? Duration { get; set; }
    public bool Parsed { get; set; }
}
