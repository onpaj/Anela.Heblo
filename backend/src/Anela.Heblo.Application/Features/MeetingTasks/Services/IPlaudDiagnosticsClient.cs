namespace Anela.Heblo.Application.Features.MeetingTasks.Services;

/// <summary>
/// Read-only diagnostics over the Plaud CLI. Only the fixed commands <c>version</c>, <c>recent</c>
/// and <c>files</c> are ever run. Implemented by the Plaud adapter on the same singleton as
/// <see cref="IPlaudClient"/> so every CLI call shares one process-wide lock.
/// </summary>
public interface IPlaudDiagnosticsClient
{
    Task<PlaudCliVersionInfo> GetCliVersionAsync(CancellationToken ct = default);

    /// <exception cref="PlaudBusyException">The CLI lock was not obtained within <paramref name="lockTimeout"/>.</exception>
    Task<PlaudDiagnosticCommandResult> RunRecentAsync(int days, TimeSpan lockTimeout, CancellationToken ct = default);

    /// <exception cref="PlaudBusyException">The CLI lock was not obtained within <paramref name="lockTimeout"/>.</exception>
    Task<PlaudDiagnosticCommandResult> RunFilesAsync(int page, int pageSize, TimeSpan lockTimeout, CancellationToken ct = default);
}
