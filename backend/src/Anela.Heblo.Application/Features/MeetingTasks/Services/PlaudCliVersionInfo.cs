namespace Anela.Heblo.Application.Features.MeetingTasks.Services;

public class PlaudCliVersionInfo
{
    public string Version { get; set; } = "unknown";
    public string? Commit { get; set; }
    public string? Built { get; set; }

    /// <summary>Exit code of the last failed version attempt when the version is "unknown".</summary>
    public int? ExitCode { get; set; }
}
