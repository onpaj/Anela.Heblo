using Anela.Heblo.Application.Features.Catalog.UseCases.GetTerminalProductCard;
using Anela.Heblo.Domain.Features.Authorization;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anela.Heblo.API.Controllers;

/// <summary>
/// Terminal (warehouse floor) product lookup. Authorized as Warehouse_Logistics, like the other
/// Terminal endpoints; submitting a stock taking stays on <see cref="StockTakingController"/>.
/// </summary>
[FeatureAuthorize(Feature.Warehouse_Logistics)]
[ApiController]
[Route("api/terminal/product")]
public class TerminalProductController : BaseApiController
{
    private readonly IMediator _mediator;

    public TerminalProductController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Resolve a scanned label value (product code or URL carrying it) to a product card.
    /// </summary>
    [HttpGet("card")]
    public async Task<ActionResult<GetTerminalProductCardResponse>> GetProductCard(
        [FromQuery] string code,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetTerminalProductCardRequest { Code = code }, cancellationToken);
        return HandleResponse(response);
    }
}
