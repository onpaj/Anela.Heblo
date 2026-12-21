namespace Anela.Heblo.Adapters.Flexi.Analytics;

public interface IFlexiAnalyticsSyncService
{
    Task<FlexiAnalyticsSyncReport> SyncAllAsync(CancellationToken ct = default);

    /// <summary>
    /// Rebuilds the materialized read models Metabase reads. Failures are logged, not thrown, so a
    /// refresh problem never masks the outcome of the ingest that preceded it.
    /// </summary>
    Task RefreshReadModelsAsync(CancellationToken ct = default);
}
