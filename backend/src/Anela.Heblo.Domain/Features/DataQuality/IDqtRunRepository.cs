using Anela.Heblo.Xcc.Persistance;

namespace Anela.Heblo.Domain.Features.DataQuality;

public interface IDqtRunRepository : IRepository<DqtRun, Guid>
{
    Task<DqtRun?> GetLatestByTestTypeAsync(DqtTestType testType, CancellationToken cancellationToken = default);
    Task<DqtRun?> GetLatestByTestTypeAndCoveredDateAsync(
        DqtTestType testType,
        DateOnly coveredDate,
        CancellationToken cancellationToken = default);
    Task<(List<DqtRun> Items, int TotalCount)> GetPaginatedAsync(
        DqtTestType? testType,
        DqtRunStatus? status,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);
    /// <summary>
    /// Returns the run without its results (null when the id is unknown). <paramref name="resultPage"/> and
    /// <paramref name="resultPageSize"/> are unused; load results via <see cref="GetInvoiceResultsAsync"/>.
    /// </summary>
    Task<DqtRun?> GetWithResultsAsync(Guid id, int resultPage, int resultPageSize, CancellationToken cancellationToken = default);
    Task<List<InvoiceDqtResult>> GetInvoiceResultsAsync(
        Guid runId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task AddResultsAsync(IEnumerable<InvoiceDqtResult> results, CancellationToken cancellationToken = default);
    Task AddDriftResultsAsync(IEnumerable<DqtDriftResult> results, CancellationToken ct = default);
    Task<(List<DqtDriftResult> Items, int TotalCount)> GetDriftResultsAsync(
        Guid runId, int page, int pageSize, CancellationToken ct = default);

    /// <summary>How many drift results of one run carry a given mismatch code.</summary>
    Task<int> CountDriftResultsByMismatchCodeAsync(
        Guid runId, int mismatchCode, CancellationToken ct = default);
}
