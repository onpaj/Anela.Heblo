using Anela.Heblo.Application.Features.MeetingTasks.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Adapters.Plaud;

/// <summary>
/// Logs the installed Plaud CLI version once at start-up (Warning, so it reaches production App
/// Insights). Registered after <see cref="PlaudTokenBootstrapper"/>; bounded to 15 s and never throws.
/// </summary>
public sealed class PlaudCliVersionLogger : IHostedService
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly IPlaudDiagnosticsClient _client;
    private readonly ILogger<PlaudCliVersionLogger> _logger;

    public PlaudCliVersionLogger(IPlaudDiagnosticsClient client, ILogger<PlaudCliVersionLogger> logger)
    {
        _client = client;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(Timeout);

            var info = await _client.GetCliVersionAsync(cts.Token);
            _logger.LogWarning(
                "Plaud CLI version {Version} (commit {Commit}, built {Built})",
                info.Version, info.Commit ?? "n/a", info.Built ?? "n/a");

            if (info.Version == "unknown")
            {
                _logger.LogWarning("Plaud CLI version could not be read (exit code {ExitCode})", info.ExitCode);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read the Plaud CLI version at start-up");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
