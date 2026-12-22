using Anela.Heblo.Domain.Features.DataQuality;
using Anela.Heblo.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Anela.Heblo.Persistence.DataQuality;

public class DqtRunRepository : BaseRepository<DqtRun, Guid>, IDqtRunRepository
{
    public DqtRunRepository(ApplicationDbContext context) : base(context)
    {
    }

    public async Task<DqtRun?> GetLatestByTestTypeAsync(DqtTestType testType, CancellationToken cancellationToken = default)
    {
        return await DbSet
            .Where(r => r.TestType == testType)
            .OrderByDescending(r => r.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<DqtRun?> GetLatestByTestTypeAndCoveredDateAsync(
        DqtTestType testType,
        DateOnly coveredDate,
        CancellationToken cancellationToken = default)
    {
        return await DbSet
            .Where(r => r.TestType == testType
                        && r.DateFrom <= coveredDate
                        && r.DateTo >= coveredDate)
            .OrderByDescending(r => r.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<(List<DqtRun> Items, int TotalCount)> GetPaginatedAsync(
        DqtTestType? testType,
        DqtRunStatus? status,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = DbSet.AsQueryable();

        if (testType.HasValue)
        {
            query = query.Where(r => r.TestType == testType.Value);
        }

        if (status.HasValue)
        {
            query = query.Where(r => r.Status == status.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(r => r.StartedAt)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task AddResultsAsync(IEnumerable<InvoiceDqtResult> results, CancellationToken cancellationToken = default)
    {
        await Context.Set<InvoiceDqtResult>().AddRangeAsync(results, cancellationToken);
    }

    public async Task AddDriftResultsAsync(IEnumerable<DqtDriftResult> results, CancellationToken ct = default)
    {
        await Context.Set<DqtDriftResult>().AddRangeAsync(results, ct);
    }

    public async Task<(List<DqtDriftResult> Items, int TotalCount)> GetDriftResultsAsync(
        Guid runId, int page, int pageSize, CancellationToken ct = default)
    {
        var query = Context.Set<DqtDriftResult>()
            .Where(r => r.DqtRunId == runId)
            .OrderBy(r => r.EntityKey);

        var totalCount = await query.CountAsync(ct);
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (items, totalCount);
    }

    public Task<int> CountDriftResultsByMismatchCodeAsync(
        Guid runId, int mismatchCode, CancellationToken ct = default) =>
        Context.Set<DqtDriftResult>()
            .CountAsync(r => r.DqtRunId == runId && r.MismatchCode == mismatchCode, ct);

    public async Task<DqtRun?> GetWithResultsAsync(Guid id, int resultPage, int resultPageSize, CancellationToken cancellationToken = default)
    {
        // Results are no longer loaded onto the run; result shapers fetch them via GetInvoiceResultsAsync.
        return await DbSet
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    public async Task<List<InvoiceDqtResult>> GetInvoiceResultsAsync(
        Guid runId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        return await Context.Set<InvoiceDqtResult>()
            .Where(r => r.DqtRunId == runId)
            .OrderBy(r => r.InvoiceCode)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
    }
}
