using MediatR;

namespace Anela.Heblo.Application.Features.Catalog.UseCases.GetTerminalProductCard;

public class GetTerminalProductCardRequest : IRequest<GetTerminalProductCardResponse>
{
    /// <summary>
    /// Raw scanned value: a product code, or a URL that carries it.
    /// </summary>
    public string Code { get; set; } = string.Empty;
}
