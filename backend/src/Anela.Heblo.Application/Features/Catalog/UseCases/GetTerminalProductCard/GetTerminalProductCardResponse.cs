using Anela.Heblo.Application.Shared;

namespace Anela.Heblo.Application.Features.Catalog.UseCases.GetTerminalProductCard;

public class GetTerminalProductCardResponse : BaseResponse
{
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string? Image { get; set; }

    /// <summary>Stock physically in the selling warehouse (not <c>Available</c>).</summary>
    public decimal WarehouseStock { get; set; }

    /// <summary>E-shop stock; the figure the stock-taking submit compares against for soft stock taking.</summary>
    public decimal EshopStock { get; set; }

    public decimal Reserve { get; set; }
    public decimal Transport { get; set; }
    public decimal Quarantine { get; set; }
    public DateTime? LastStockTaking { get; set; }

    public GetTerminalProductCardResponse() : base() { }

    public GetTerminalProductCardResponse(ErrorCodes errorCode, Dictionary<string, string>? parameters = null)
        : base(errorCode, parameters) { }
}
