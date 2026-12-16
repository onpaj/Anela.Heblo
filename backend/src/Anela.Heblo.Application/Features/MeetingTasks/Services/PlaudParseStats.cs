namespace Anela.Heblo.Application.Features.MeetingTasks.Services;

public class PlaudParseStats
{
    public int StdoutLength { get; set; }
    public bool NoRecordingsMessage { get; set; }
    public int? ReportedCount { get; set; }
    public int RawRowCount { get; set; }
    public int ParsedCount { get; set; }
    public List<PlaudDroppedRowShape> DroppedRowShapes { get; set; } = new();
}
