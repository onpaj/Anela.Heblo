namespace Anela.Heblo.Application.Features.MeetingTasks.Services;

/// <summary>Shape (never text) of a CLI output row the parser dropped.</summary>
public class PlaudDroppedRowShape
{
    public int TokenCount { get; set; }
    public int FirstTokenLength { get; set; }
    public string FirstTokenPattern { get; set; } = string.Empty;
    public bool HasAnsi { get; set; }
}
