using Anela.Heblo.Application.Features.MeetingTasks.Services;
using Anela.Heblo.Application.Shared;

namespace Anela.Heblo.Application.Features.MeetingTasks.UseCases.GetPlaudDiagnostics;

public class GetPlaudDiagnosticsResponse : BaseResponse
{
    public DateTime GeneratedAtUtc { get; set; }
    public PlaudDiagnosticsCliDto Cli { get; set; } = new();
    public PlaudDiagnosticsRecentDto Recent { get; set; } = new();
    public PlaudDiagnosticsFilesDto Files { get; set; } = new();
    public PlaudDiagnosticsHebloDto Heblo { get; set; } = new();
}

public class PlaudDiagnosticsCliDto
{
    public string Version { get; set; } = "unknown";
    public string? Commit { get; set; }
    public string? Built { get; set; }
}

public class PlaudDiagnosticsErrorDto
{
    public string? Type { get; set; }
    public string? Code { get; set; }
    public string? Message { get; set; }
}

public class PlaudDiagnosticsRowDto
{
    public int LineNo { get; set; }
    public string IdRaw { get; set; } = string.Empty;
    public string? IdParsed { get; set; }
    public string IdShape { get; set; } = string.Empty;
    public string? NameMasked { get; set; }
    public string? Date { get; set; }
    public string? Duration { get; set; }
    public bool Parsed { get; set; }

    /// <summary>Null when the id was not parsed.</summary>
    public bool? AlreadyInHeblo { get; set; }

    /// <summary>Null when the id was not parsed.</summary>
    public bool? DeletedInHeblo { get; set; }
}

public class PlaudDiagnosticsRecentDto
{
    public List<string> Args { get; set; } = new();
    public int? ExitCode { get; set; }
    public long DurationMs { get; set; }
    public PlaudDiagnosticsErrorDto? Error { get; set; }
    public string Stderr { get; set; } = string.Empty;
    public PlaudParseStats Stats { get; set; } = new();
    public List<PlaudDiagnosticsRowDto> Rows { get; set; } = new();
}

public class PlaudDiagnosticsFilesDto
{
    public List<string> Args { get; set; } = new();
    public int? ExitCode { get; set; }
    public long DurationMs { get; set; }
    public PlaudDiagnosticsErrorDto? Error { get; set; }
    public string Stderr { get; set; } = string.Empty;
    public int RowCount { get; set; }
    public List<PlaudDiagnosticsRowDto> Rows { get; set; } = new();
}

public class PlaudDiagnosticsHebloDto
{
    public DateTime? LastIngestedAtUtc { get; set; }
    public int TranscriptCount { get; set; }
}
