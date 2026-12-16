using Anela.Heblo.Application.Features.MeetingTasks.Services;
using Anela.Heblo.Domain.Features.MeetingTasks;
using Anela.Heblo.Domain.Features.Users;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Application.Features.MeetingTasks.UseCases.GetPlaudDiagnostics;

/// <summary>
/// Read-only Plaud diagnostics: runs only the fixed CLI commands version/recent/files through
/// <see cref="IPlaudDiagnosticsClient"/> and compares the parsed ids with the database.
/// Recording names are masked, nothing is written. <see cref="PlaudBusyException"/> propagates.
/// </summary>
public class GetPlaudDiagnosticsHandler : IRequestHandler<GetPlaudDiagnosticsRequest, GetPlaudDiagnosticsResponse>
{
    private readonly IPlaudDiagnosticsClient _client;
    private readonly IMeetingTranscriptRepository _repository;
    private readonly ICurrentUserService _currentUser;
    private readonly IOptions<MeetingTasksOptions> _options;
    private readonly ILogger<GetPlaudDiagnosticsHandler> _logger;

    public GetPlaudDiagnosticsHandler(
        IPlaudDiagnosticsClient client,
        IMeetingTranscriptRepository repository,
        ICurrentUserService currentUser,
        IOptions<MeetingTasksOptions> options,
        ILogger<GetPlaudDiagnosticsHandler> logger)
    {
        _client = client;
        _repository = repository;
        _currentUser = currentUser;
        _options = options;
        _logger = logger;
    }

    public async Task<GetPlaudDiagnosticsResponse> Handle(
        GetPlaudDiagnosticsRequest request,
        CancellationToken cancellationToken)
    {
        var lockTimeout = TimeSpan.FromSeconds(_options.Value.DiagnosticsLockTimeoutSeconds);

        var version = await _client.GetCliVersionAsync(cancellationToken);
        var recent = await _client.RunRecentAsync(request.Days, lockTimeout, cancellationToken);
        var files = await _client.RunFilesAsync(1, request.FilesPageSize, lockTimeout, cancellationToken);

        var parsedIds = recent.Rows.Concat(files.Rows)
            .Where(r => r.Parsed && !string.IsNullOrEmpty(r.IdParsed))
            .Select(r => r.IdParsed!)
            .Distinct()
            .ToList();

        var existing = await _repository.GetExistingPlaudIdsAsync(parsedIds, cancellationToken);
        var deleted = await _repository.GetDeletedPlaudIdsAsync(parsedIds, cancellationToken);
        var (lastIngested, count) = await _repository.GetIngestStatsAsync(cancellationToken);

        var user = _currentUser.GetCurrentUser();
        _logger.LogInformation(
            "Plaud diagnostics requested by {CallerId} (client app {ClientAppId}): days={Days}, filesPageSize={FilesPageSize}, recentExitCode={RecentExitCode}, filesExitCode={FilesExitCode}",
            user.Id ?? "unknown", _currentUser.ClientAppId ?? "none", request.Days, request.FilesPageSize,
            recent.ExitCode, files.ExitCode);

        return new GetPlaudDiagnosticsResponse
        {
            GeneratedAtUtc = DateTime.UtcNow,
            Cli = new PlaudDiagnosticsCliDto { Version = version.Version, Commit = version.Commit, Built = version.Built },
            Recent = new PlaudDiagnosticsRecentDto
            {
                Args = recent.Args,
                ExitCode = recent.ExitCode,
                DurationMs = recent.DurationMs,
                Error = MapError(recent),
                Stderr = recent.Stderr,
                Stats = recent.Stats,
                Rows = MapRows(recent.Rows, existing, deleted),
            },
            Files = new PlaudDiagnosticsFilesDto
            {
                Args = files.Args,
                ExitCode = files.ExitCode,
                DurationMs = files.DurationMs,
                Error = MapError(files),
                Stderr = files.Stderr,
                RowCount = files.Rows.Count,
                Rows = MapRows(files.Rows, existing, deleted),
            },
            Heblo = new PlaudDiagnosticsHebloDto { LastIngestedAtUtc = lastIngested, TranscriptCount = count },
        };
    }

    private static PlaudDiagnosticsErrorDto? MapError(PlaudDiagnosticCommandResult result)
    {
        if (result.ErrorType is null && result.ErrorCode is null && result.ErrorMessage is null)
            return null;

        return new PlaudDiagnosticsErrorDto
        {
            Type = result.ErrorType,
            Code = result.ErrorCode,
            Message = result.ErrorMessage,
        };
    }

    private static List<PlaudDiagnosticsRowDto> MapRows(
        IEnumerable<PlaudOutputRow> rows, HashSet<string> existing, HashSet<string> deleted)
    {
        return rows.Select(r =>
        {
            var hasId = r.Parsed && !string.IsNullOrEmpty(r.IdParsed);
            return new PlaudDiagnosticsRowDto
            {
                LineNo = r.LineNo,
                IdRaw = r.IdRaw,
                IdParsed = r.IdParsed,
                IdShape = r.IdShape,
                NameMasked = r.NameMasked,
                Date = r.Date,
                Duration = r.Duration,
                Parsed = r.Parsed,
                AlreadyInHeblo = hasId ? existing.Contains(r.IdParsed!) : null,
                DeletedInHeblo = hasId ? deleted.Contains(r.IdParsed!) : null,
            };
        }).ToList();
    }
}
