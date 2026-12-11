using System.Globalization;
using Anela.Heblo.Domain.Features.ProductRecommendations;
using Microsoft.EntityFrameworkCore;

namespace Anela.Heblo.Persistence.ProductRecommendations;

public class ProductRecommendationRepository : IProductRecommendationRepository
{
    private static readonly StringComparer KeywordComparer =
        StringComparer.Create(new CultureInfo("cs-CZ"), ignoreCase: true);

    private readonly ApplicationDbContext _context;

    public ProductRecommendationRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<ProductRecommendation>> GetActiveByKeyAsync(
        RecommendationKeyType keyType, string productKey, CancellationToken ct)
    {
        return await _context.ProductRecommendations
            .AsNoTracking()
            .Where(r => !r.IsDeleted && r.KeyType == keyType && r.ProductKey == productKey)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .ToListAsync(ct);
    }

    public Task<ProductRecommendation?> GetActiveByIdAsync(int id, CancellationToken ct)
    {
        return _context.ProductRecommendations
            .FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted, ct);
    }

    public async Task<IReadOnlyList<string>> GetDistinctKeywordsAsync(string? search, int limit, CancellationToken ct)
    {
        // Flattens in memory: recommendation volume is low, and this avoids depending on EF
        // translating SelectMany over primitive collections.
        var rows = await _context.ProductRecommendations
            .AsNoTracking()
            .Where(r => !r.IsDeleted)
            .OrderBy(r => r.Id)
            .Select(r => r.Keywords)
            .ToListAsync(ct);

        var distinct = rows
            .SelectMany(k => k)
            .GroupBy(k => k, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First());

        if (!string.IsNullOrWhiteSpace(search))
            distinct = distinct.Where(k => k.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase));

        return distinct.OrderBy(k => k, KeywordComparer).Take(limit).ToList();
    }

    public async Task AddAsync(ProductRecommendation entity, CancellationToken ct)
    {
        await _context.ProductRecommendations.AddAsync(entity, ct);
    }

    public Task SaveChangesAsync(CancellationToken ct) => _context.SaveChangesAsync(ct);
}
