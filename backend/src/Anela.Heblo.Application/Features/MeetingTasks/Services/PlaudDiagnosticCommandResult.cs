namespace Anela.Heblo.Application.Features.MeetingTasks.Services;

public class PlaudDiagnosticCommandResult
{
    public List<string> Args { get; set; } = new();
    public int? ExitCode { get; set; }
    public long DurationMs { get; set; }
    public string? ErrorType { get; set; }
    public string? ErrorCode { get; set; }

    /// <summary>Redacted.</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>Redacted, at most 2000 characters.</summary>
    public string Stderr { get; set; } = string.Empty;
    public PlaudParseStats Stats { get; set; } = new();
    public List<PlaudOutputRow> Rows { get; set; } = new();
}
