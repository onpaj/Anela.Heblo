using Anela.Heblo.Application.Features.MeetingTasks.Services;
using Anela.Heblo.Application.Features.MeetingTasks.UseCases.GetPlaudDiagnostics;
using Anela.Heblo.Domain.Features.Authorization;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Anela.Heblo.API.Controllers;

/// <summary>Read-only Plaud CLI diagnostics for administrators and service identities.</summary>
[FeatureAuthorize(Feature.Admin_IntegrationDiagnostics)]
[ApiController]
[Route("api/admin/plaud")]
public class PlaudDiagnosticsController : BaseApiController
{
    private readonly IMediator _mediator;

    public PlaudDiagnosticsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet("diagnostics")]
    [ProducesResponseType(typeof(GetPlaudDiagnosticsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(PlaudBusyResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<GetPlaudDiagnosticsResponse>> GetDiagnostics(
        [FromQuery] int days = 14,
        [FromQuery] int filesPageSize = 50,
        CancellationToken cancellationToken = default)
    {
        if (days is < 1 or > 365)
            return BadRequest(new { error = "InvalidDays", message = "days must be between 1 and 365." });

        if (filesPageSize is < 10 or > 100)
            return BadRequest(new { error = "InvalidFilesPageSize", message = "filesPageSize must be between 10 and 100." });

        try
        {
            var response = await _mediator.Send(
                new GetPlaudDiagnosticsRequest { Days = days, FilesPageSize = filesPageSize },
                cancellationToken);
            return Ok(response);
        }
        catch (PlaudBusyException)
        {
            return StatusCode(StatusCodes.Status409Conflict, new PlaudBusyResponse());
        }
    }
}

public class PlaudBusyResponse
{
    public string Error { get; set; } = "PlaudBusy";
    public string Message { get; set; } = "Plaud polling is running, try again in a minute.";
}
