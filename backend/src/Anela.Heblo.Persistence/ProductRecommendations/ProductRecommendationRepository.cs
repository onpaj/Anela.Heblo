using Anela.Heblo.Domain.Features.ProductRecommendations;
using Microsoft.EntityFrameworkCore;

namespace Anela.Heblo.Persistence.ProductRecommendations;

public class ProductRecommendationRepository : IProductRecommendationRepository
{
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

    public async Task<IReadOnlyList<ProductRecommendation>> GetActiveByKeywordsAsync(
        IReadOnlyCollection<string> keywords, CancellationToken ct)
    {
        if (keywords.Count == 0)
            return [];

        var lowered = keywords.Select(k => k.ToLowerInvariant()).Distinct().ToArray();

        return await _context.ProductRecommendations
            .FromSql($"""
                SELECT r.*
                FROM public."ProductRecommendations" r
                WHERE NOT r."IsDeleted"
                  AND EXISTS (SELECT 1 FROM unnest(r."Keywords") k WHERE lower(k) = ANY({lowered}))
                """)
            .AsNoTracking()
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ProductRecommendation>> GetActiveByProductKeysAsync(
        RecommendationKeyType keyType, IReadOnlyCollection<string> productKeys, CancellationToken ct)
    {
        if (productKeys.Count == 0)
            return [];

        var keys = productKeys.ToArray();
        return await _context.ProductRecommendations
            .AsNoTracking()
            .Where(r => !r.IsDeleted && r.KeyType == keyType && keys.Contains(r.ProductKey))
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
        // Distinct, filter, order and limit all run in the database so the cost tracks the
        // result size, not the table. Case-insensitive dedupe keeps the spelling from the
        // oldest recommendation (lowest Id, then position in its keyword array).
        // An empty search matches everything (strpos(x, '') = 1), which avoids an untyped null parameter.
        var term = string.IsNullOrWhiteSpace(search) ? string.Empty : search.Trim();

        return await _context.Database
            .SqlQuery<string>($"""
                SELECT d."Value"
                FROM (
                    SELECT DISTINCT ON (lower(kw.keyword)) kw.keyword AS "Value"
                    FROM public."ProductRecommendations" r
                    CROSS JOIN LATERAL unnest(r."Keywords") WITH ORDINALITY AS kw(keyword, position)
                    WHERE NOT r."IsDeleted"
                      AND strpos(lower(kw.keyword), lower({term})) > 0
                    ORDER BY lower(kw.keyword), r."Id", kw.position
                ) d
                ORDER BY lower(d."Value"), d."Value"
                LIMIT {limit}
                """)
            .ToListAsync(ct);
    }

    public async Task AddAsync(ProductRecommendation entity, CancellationToken ct)
    {
        await _context.ProductRecommendations.AddAsync(entity, ct);
    }

    public Task SaveChangesAsync(CancellationToken ct) => _context.SaveChangesAsync(ct);
}
