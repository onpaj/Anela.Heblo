using Anela.Heblo.Application.Features.MeetingTasks.Services;
using Anela.Heblo.Domain.Features.MeetingTasks;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Application.Features.MeetingTasks.UseCases.IngestPlaudRecording;

public sealed class IngestPlaudRecordingHandler : IRequestHandler<IngestPlaudRecordingRequest, IngestPlaudRecordingResponse>
{
    private readonly IMeetingTranscriptRepository _repository;
    private readonly IPlaudClient _plaudClient;
    private readonly IMeetingTaskExtractor _extractor;
    private readonly IMeetingUserDirectory _userDirectory;
    private readonly IOptions<MeetingTasksOptions> _options;
    private readonly ILogger<IngestPlaudRecordingHandler> _logger;

    public IngestPlaudRecordingHandler(
        IMeetingTranscriptRepository repository,
        IPlaudClient plaudClient,
        IMeetingTaskExtractor extractor,
        IMeetingUserDirectory userDirectory,
        IOptions<MeetingTasksOptions> options,
        ILogger<IngestPlaudRecordingHandler> logger)
    {
        _repository = repository;
        _plaudClient = plaudClient;
        _extractor = extractor;
        _userDirectory = userDirectory;
        _options = options;
        _logger = logger;
    }

    public async Task<IngestPlaudRecordingResponse> Handle(
        IngestPlaudRecordingRequest request,
        CancellationToken cancellationToken)
    {
        // Check if recording already exists (idempotency)
        var existing = await _repository.GetByPlaudIdAsync(request.PlaudRecordingId, cancellationToken);
        var maxAttempts = Math.Max(1, _options.Value.MaxExtractionAttempts);
        if (existing is not null
            && (existing.Status != MeetingTranscriptStatus.ExtractionFailed
                || existing.ExtractionFailureCount >= maxAttempts))
        {
            // Includes ExtractionFailed markers at/above the cap: skipped cheaply, no Plaud/Claude calls.
            _logger.LogDebug("Recording {RecordingId} already ingested, skipping", request.PlaudRecordingId);
            return new IngestPlaudRecordingResponse { Skipped = true };
        }

        // Recording was deliberately deleted by a user — never bring it back
        if (await _repository.IsPlaudRecordingDeletedAsync(request.PlaudRecordingId, cancellationToken))
        {
            _logger.LogInformation(
                "Recording {RecordingId} was deleted by a user, not re-ingesting", request.PlaudRecordingId);
            return new IngestPlaudRecordingResponse { Skipped = true };
        }

        // Check if Plaud has finished generating transcript + summary for this recording
        var detail = await _plaudClient.GetFileDetailAsync(request.PlaudRecordingId, cancellationToken);
        if (!detail.IsGenerated)
        {
            _logger.LogInformation("Recording {RecordingId} not yet generated on Plaud, skipping", request.PlaudRecordingId);
            return new IngestPlaudRecordingResponse { Skipped = true, NotGenerated = true };
        }

        // Fetch transcript and summary from Plaud
        var transcript = await _plaudClient.GetTranscriptAsync(request.PlaudRecordingId, cancellationToken);
        var summaryResult = await _plaudClient.GetSummaryAsync(request.PlaudRecordingId, cancellationToken);

        // Extract tasks and participants using the meeting task extractor
        MeetingExtractionResult extraction;
        try
        {
            extraction = await _extractor.ExtractAsync(summaryResult.MarkdownContent, transcript, cancellationToken);
        }
        catch (MeetingTaskExtractionFailedException ex)
        {
            _logger.LogError(
                ex,
                "Failed to extract tasks for recording {RecordingId} after {AttemptCount} attempts",
                request.PlaudRecordingId,
                ex.AttemptCount);

            await RecordExtractionFailureAsync(
                existing, request, summaryResult.MarkdownContent, transcript, maxAttempts, cancellationToken);
            return new IngestPlaudRecordingResponse { Success = false };
        }

        // Prefer the human-set recording name; fall back to the summary headline
        var subject = !string.IsNullOrWhiteSpace(request.Name)
            ? request.Name
            : summaryResult.Headline;

        if (existing is not null)
        {
            // Automatic retry of a failure marker (MaxExtractionAttempts > 1) succeeded: fill the marker in.
            existing.Subject = subject;
            existing.Summary = summaryResult.MarkdownContent;
            existing.RawTranscript = transcript;
            existing.Status = MeetingTranscriptStatus.PendingReview;
            existing.ExtractionFailureCount = 0;
            existing.Participants = extraction.Participants;
            existing.Tasks = extraction.Tasks.Select(t => NewProposedTask(existing.Id, t)).ToList();
            await _repository.SaveChangesAsync(cancellationToken);
            _logger.LogInformation(
                "Ingested recording {RecordingId} on retry with {TaskCount} tasks",
                request.PlaudRecordingId, existing.Tasks.Count);
            return new IngestPlaudRecordingResponse { Success = true, TranscriptId = existing.Id };
        }

        // Create MeetingTranscript entity
        var transcriptId = Guid.NewGuid();
        var entity = new MeetingTranscript
        {
            Id = transcriptId,
            PlaudRecordingId = request.PlaudRecordingId,
            PlaudCreatedAt = request.PlaudCreatedAt,
            Subject = subject,
            Summary = summaryResult.MarkdownContent,
            RawTranscript = transcript,
            Status = MeetingTranscriptStatus.PendingReview,
            ReceivedAt = DateTime.UtcNow,
            Participants = extraction.Participants,
            Tasks = extraction.Tasks.Select(t => NewProposedTask(transcriptId, t)).ToList()
        };

        // Persist the entity
        await _repository.AddAsync(entity, cancellationToken);
        await _repository.SaveChangesAsync(cancellationToken);

        // Log success
        _logger.LogInformation(
            "Ingested recording {RecordingId} ({Name}) with {TaskCount} tasks",
            request.PlaudRecordingId,
            request.Name,
            entity.Tasks.Count);

        return new IngestPlaudRecordingResponse { Success = true, TranscriptId = entity.Id };
    }

    private ProposedTask NewProposedTask(Guid transcriptId, ExtractedTask t) => new()
    {
        Id = Guid.NewGuid(),
        MeetingTranscriptId = transcriptId,
        Title = t.Title,
        Description = t.Description,
        Assignee = t.Assignee,
        AssigneeEmail = ResolveAssigneeEmail(t),
        DueDate = t.DueDate,
        Status = ProposedTaskStatus.Pending,
        IsManuallyAdded = false
    };

    private async Task RecordExtractionFailureAsync(
        MeetingTranscript? existing,
        IngestPlaudRecordingRequest request,
        string summary,
        string transcript,
        int maxAttempts,
        CancellationToken cancellationToken)
    {
        var marker = existing;
        if (marker is null)
        {
            // Stub transcript: keeps the recording discoverable (list + reimport) and stops re-ingestion.
            marker = new MeetingTranscript
            {
                Id = Guid.NewGuid(),
                PlaudRecordingId = request.PlaudRecordingId,
                PlaudCreatedAt = request.PlaudCreatedAt,
                Subject = !string.IsNullOrWhiteSpace(request.Name) ? request.Name : request.PlaudRecordingId,
                Summary = summary,
                RawTranscript = transcript,
                Status = MeetingTranscriptStatus.ExtractionFailed,
                ReceivedAt = DateTime.UtcNow,
                ExtractionFailureCount = 0
            };
            await _repository.AddAsync(marker, cancellationToken);
        }

        marker.ExtractionFailureCount++;
        await _repository.SaveChangesAsync(cancellationToken);

        if (marker.ExtractionFailureCount >= maxAttempts)
        {
            _logger.LogWarning(
                "Recording {RecordingId} marked as ExtractionFailed after {Failures} failed run(s); it will not be retried automatically (use reimport)",
                request.PlaudRecordingId, marker.ExtractionFailureCount);
        }
    }

    private string? ResolveAssigneeEmail(ExtractedTask task)
    {
        if (!string.IsNullOrWhiteSpace(task.AssigneeEmail))
            return task.AssigneeEmail;

        return _userDirectory.Resolve(task.Assignee)?.Email;
    }
}
