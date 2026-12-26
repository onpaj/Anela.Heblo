using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Catalog;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Application.Features.Catalog.UseCases.GetTerminalProductCard;

/// <summary>
/// Slim product lookup for the Terminal product-scan flow. The label carries the product code
/// (possibly wrapped in a URL); the catalog has no EAN field, so the code is the only key.
/// </summary>
public class GetTerminalProductCardHandler : IRequestHandler<GetTerminalProductCardRequest, GetTerminalProductCardResponse>
{
    private static readonly string[] CodeQueryKeys = { "code", "productcode", "product", "sku" };

    private readonly ICatalogRepository _catalogRepository;
    private readonly ILogger<GetTerminalProductCardHandler> _logger;

    public GetTerminalProductCardHandler(
        ICatalogRepository catalogRepository,
        ILogger<GetTerminalProductCardHandler> logger)
    {
        _catalogRepository = catalogRepository;
        _logger = logger;
    }

    public async Task<GetTerminalProductCardResponse> Handle(GetTerminalProductCardRequest request, CancellationToken cancellationToken)
    {
        var code = ExtractCode(request.Code);
        if (string.IsNullOrEmpty(code))
        {
            return new GetTerminalProductCardResponse(ErrorCodes.RequiredFieldMissing,
                new Dictionary<string, string> { { "Field", "Code" } });
        }

        var product = await FindAsync(code, cancellationToken);
        if (product == null)
        {
            _logger.LogWarning("Terminal product scan: no catalog product for scanned value {Code}", code);
            return new GetTerminalProductCardResponse(ErrorCodes.ProductNotFound,
                new Dictionary<string, string> { { "productCode", code } });
        }

        return new GetTerminalProductCardResponse
        {
            ProductCode = product.ProductCode,
            ProductName = product.ProductName,
            Image = product.Image,
            WarehouseStock = product.Stock.WarehouseStock,
            EshopStock = product.Stock.Eshop,
            Reserve = product.Stock.Reserve,
            Transport = product.Stock.Transport,
            Quarantine = product.Stock.Quarantine,
            LastStockTaking = product.LastStockTaking,
        };
    }

    private async Task<CatalogAggregate?> FindAsync(string code, CancellationToken ct)
    {
        var product = await _catalogRepository.GetByIdAsync(code, ct)
                      ?? await _catalogRepository.GetByIdAsync(code.ToUpperInvariant(), ct);
        if (product != null) return product;

        var all = await _catalogRepository.GetAllAsync(ct);
        return all.FirstOrDefault(p => string.Equals(p.ProductCode, code, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Plain value -> trimmed. URL -> a code-like query parameter, else the last non-empty path segment.
    /// </summary>
    internal static string ExtractCode(string? scanned)
    {
        var value = scanned?.Trim() ?? string.Empty;
        if (value.Length == 0) return value;

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=', 2);
                if (kv.Length == 2 && CodeQueryKeys.Contains(kv[0].ToLowerInvariant()))
                {
                    var fromQuery = Uri.UnescapeDataString(kv[1]).Trim();
                    if (fromQuery.Length > 0) return fromQuery;
                }
            }

            var segment = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            return segment == null ? string.Empty : Uri.UnescapeDataString(segment).Trim();
        }

        return value;
    }
}
