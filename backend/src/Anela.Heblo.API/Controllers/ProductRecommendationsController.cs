using Anela.Heblo.Application.Features.ProductRecommendations.Contracts;
using Anela.Heblo.Domain.Features.Authorization;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anela.Heblo.API.Controllers;

[FeatureAuthorize(Feature.Customer_ProductRecommendations)]
[ApiController]
[Route("api/product-recommendations")]
public class ProductRecommendationsController : BaseApiController
{
    private readonly IMediator _mediator;

    public ProductRecommendationsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet("")]
    public async Task<ActionResult<GetProductRecommendationsResponse>> GetRecommendations(
        [FromQuery] GetProductRecommendationsRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(request, cancellationToken);
        return HandleResponse(response);
    }

    [HttpGet("keywords")]
    public async Task<ActionResult<GetRecommendationKeywordsResponse>> GetKeywords(
        [FromQuery] GetRecommendationKeywordsRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(request, cancellationToken);
        return HandleResponse(response);
    }

    [HttpPost("")]
    [FeatureAuthorize(Feature.Customer_ProductRecommendations, AccessLevel.Write)]
    public async Task<ActionResult<CreateProductRecommendationResponse>> Create(
        [FromBody] CreateProductRecommendationRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(request, cancellationToken);
        return HandleResponse(response);
    }

    [HttpPut("{id:int}")]
    [FeatureAuthorize(Feature.Customer_ProductRecommendations, AccessLevel.Write)]
    public async Task<ActionResult<UpdateProductRecommendationResponse>> Update(
        int id,
        [FromBody] UpdateProductRecommendationRequest request,
        CancellationToken cancellationToken = default)
    {
        request.Id = id;
        var response = await _mediator.Send(request, cancellationToken);
        return HandleResponse(response);
    }

    [HttpDelete("{id:int}")]
    [FeatureAuthorize(Feature.Customer_ProductRecommendations, AccessLevel.Write)]
    public async Task<ActionResult<DeleteProductRecommendationResponse>> Delete(
        int id,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new DeleteProductRecommendationRequest { Id = id }, cancellationToken);
        return HandleResponse(response);
    }
}
