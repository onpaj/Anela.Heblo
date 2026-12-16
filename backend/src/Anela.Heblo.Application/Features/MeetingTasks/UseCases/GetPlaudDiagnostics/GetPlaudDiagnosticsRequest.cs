using MediatR;

namespace Anela.Heblo.Application.Features.MeetingTasks.UseCases.GetPlaudDiagnostics;

public class GetPlaudDiagnosticsRequest : IRequest<GetPlaudDiagnosticsResponse>
{
    /// <summary>1-365 (validated by the controller).</summary>
    public int Days { get; set; } = 14;

    /// <summary>10-100 (validated by the controller).</summary>
    public int FilesPageSize { get; set; } = 50;
}
