using System.Text.Json;
using Anela.Heblo.Application.Features.MeetingTasks;
using Anela.Heblo.Application.Features.MeetingTasks.Services;
using Anela.Heblo.Application.Features.MeetingTasks.UseCases.GetPlaudDiagnostics;
using Anela.Heblo.Domain.Features.MeetingTasks;
using Anela.Heblo.Domain.Features.Users;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace Anela.Heblo.Tests.Features.MeetingTasks;

public sealed class GetPlaudDiagnosticsHandlerTests
{
    private const string IdA = "61d1aaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string IdB = "62d2bbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string SecretName = "Board meeting about salaries";

    private readonly Mock<IPlaudDiagnosticsClient> _client = new();
    private readonly Mock<IMeetingTranscriptRepository> _repository = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();
    private readonly List<(LogLevel Level, string Message)> _logs = new();
    private readonly GetPlaudDiagnosticsHandler _handler;

    public GetPlaudDiagnosticsHandlerTests()
    {
        _client.Setup(c => c.GetCliVersionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlaudCliVersionInfo { Version = "0.3.20", Commit = "36a03c2", Built = "2026-12-14T02:16:32Z" });
        _client.Setup(c => c.RunRecentAsync(It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Recent());
        _client.Setup(c => c.RunFilesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Files());

        _repository.Setup(r => r.GetExistingPlaudIdsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HashSet<string> { IdA });
        _repository.Setup(r => r.GetDeletedPlaudIdsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HashSet<string> { IdB });
        _repository.Setup(r => r.GetIngestStatsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((new DateTime(2026, 12, 9, 12, 30, 0, DateTimeKind.Utc), 160));

        _currentUser.Setup(c => c.GetCurrentUser()).Returns(new CurrentUser("oid-1", "Agent", null, true));
        _currentUser.SetupGet(c => c.ClientAppId).Returns("client-app-1");

        var logger = new Mock<ILogger<GetPlaudDiagnosticsHandler>>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        logger.Setup(l => l.Log(
                It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(i =>
            {
                var state = i.Arguments[2];
                var formatter = i.Arguments[4];
                var msg = (string)formatter.GetType().GetMethod("Invoke")!.Invoke(formatter, new[] { state, i.Arguments[3] })!;
                _logs.Add(((LogLevel)i.Arguments[0], msg));
            }));

        _handler = new GetPlaudDiagnosticsHandler(
            _client.Object,
            _repository.Object,
            _currentUser.Object,
            Options.Create(new MeetingTasksOptions { DiagnosticsLockTimeoutSeconds = 7 }),
            logger.Object);
    }

    private static PlaudDiagnosticCommandResult Recent() => new()
    {
        Args = new List<string> { "recent", "--days", "14" },
        ExitCode = 0,
        DurationMs = 2100,
        Stderr = "Fetching",
        Stats = new PlaudParseStats { StdoutLength = 100, ReportedCount = 3, RawRowCount = 3, ParsedCount = 2 },
        Rows = new List<PlaudOutputRow>
        {
            new() { LineNo = 2, IdRaw = "of_" + IdA, IdParsed = IdA, IdShape = "of_+hex32", NameMasked = "name(len=10)#aaaaaa", Date = "2026-12-15", Duration = "00:42:10", Parsed = true },
            new() { LineNo = 3, IdRaw = "of_" + IdB, IdParsed = IdB, IdShape = "of_+hex32", NameMasked = "name(len=10)#bbbbbb", Date = "2026-12-14", Duration = "00:10:00", Parsed = true },
            new() { LineNo = 4, IdRaw = "weird-id", IdParsed = null, IdShape = "other", NameMasked = "name(len=5)#cccccc", Date = "2026-12-13", Duration = "00:01:00", Parsed = false },
        },
    };

    private static PlaudDiagnosticCommandResult Files() => new()
    {
        Args = new List<string> { "files", "--page", "1", "--page-size", "50" },
        ExitCode = 1,
        DurationMs = 1800,
        ErrorType = "PlaudCliException",
        ErrorCode = "AUTH_FAILED",
        ErrorMessage = "denied",
        Stderr = "bad",
        Rows = new List<PlaudOutputRow>
        {
            new() { LineNo = 3, IdRaw = IdA, IdParsed = IdA, IdShape = "hex32", NameMasked = "name(len=10)#aaaaaa", Parsed = true },
        },
    };

    [Fact]
    public async Task Handle_ReturnsVersionAndCommandSections()
    {
        var response = await _handler.Handle(new GetPlaudDiagnosticsRequest { Days = 14, FilesPageSize = 50 }, default);

        response.Success.Should().BeTrue();
        response.Cli.Version.Should().Be("0.3.20");
        response.Cli.Commit.Should().Be("36a03c2");
        response.Cli.Built.Should().Be("2026-12-14T02:16:32Z");
        response.Recent.Args.Should().Equal("recent", "--days", "14");
        response.Recent.ExitCode.Should().Be(0);
        response.Recent.DurationMs.Should().Be(2100);
        response.Recent.Error.Should().BeNull();
        response.Recent.Stats.ParsedCount.Should().Be(2);
        response.Files.Error.Should().NotBeNull();
        response.Files.Error!.Type.Should().Be("PlaudCliException");
        response.Files.Error.Code.Should().Be("AUTH_FAILED");
        response.Files.Error.Message.Should().Be("denied");
        response.Files.RowCount.Should().Be(1);
        response.Heblo.TranscriptCount.Should().Be(160);
        response.Heblo.LastIngestedAtUtc.Should().Be(new DateTime(2026, 12, 9, 12, 30, 0, DateTimeKind.Utc));
        response.GeneratedAtUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Handle_PassesDaysPageSizeAndConfiguredLockTimeout()
    {
        await _handler.Handle(new GetPlaudDiagnosticsRequest { Days = 30, FilesPageSize = 20 }, default);

        _client.Verify(c => c.RunRecentAsync(30, TimeSpan.FromSeconds(7), It.IsAny<CancellationToken>()), Times.Once);
        _client.Verify(c => c.RunFilesAsync(1, 20, TimeSpan.FromSeconds(7), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_FlagsAlreadyInHebloAndDeletedForParsedIds_AndNullForUnparsed()
    {
        var response = await _handler.Handle(new GetPlaudDiagnosticsRequest { Days = 14, FilesPageSize = 50 }, default);

        var rows = response.Recent.Rows;
        rows[0].AlreadyInHeblo.Should().BeTrue();
        rows[0].DeletedInHeblo.Should().BeFalse();
        rows[1].AlreadyInHeblo.Should().BeFalse();
        rows[1].DeletedInHeblo.Should().BeTrue();
        rows[2].AlreadyInHeblo.Should().BeNull();
        rows[2].DeletedInHeblo.Should().BeNull();
        response.Files.Rows[0].AlreadyInHeblo.Should().BeTrue();

        _repository.Verify(r => r.GetExistingPlaudIdsAsync(
            It.Is<IReadOnlyCollection<string>>(ids => ids.OrderBy(x => x).SequenceEqual(new[] { IdA, IdB }.OrderBy(x => x))),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_ResponseContainsOnlyMaskedNames()
    {
        var recent = Recent();
        recent.Rows[0].NameMasked = PlaudOutputRedactor.MaskName(SecretName);
        _client.Setup(c => c.RunRecentAsync(It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).ReturnsAsync(recent);

        var response = await _handler.Handle(new GetPlaudDiagnosticsRequest { Days = 14, FilesPageSize = 50 }, default);

        var json = JsonSerializer.Serialize(response);
        json.Should().NotContain(SecretName);
        response.Recent.Rows[0].NameMasked.Should().StartWith("name(len=28)#");
    }

    [Fact]
    public async Task Handle_NoRows_ReturnsEmptyListsAndSkipsIdLookups()
    {
        _client.Setup(c => c.RunRecentAsync(It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlaudDiagnosticCommandResult { ExitCode = 0 });
        _client.Setup(c => c.RunFilesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlaudDiagnosticCommandResult { ExitCode = 0 });

        var response = await _handler.Handle(new GetPlaudDiagnosticsRequest { Days = 14, FilesPageSize = 50 }, default);

        response.Recent.Rows.Should().BeEmpty();
        response.Files.RowCount.Should().Be(0);
        _repository.Verify(r => r.GetExistingPlaudIdsAsync(
            It.Is<IReadOnlyCollection<string>>(ids => ids.Count == 0), It.IsAny<CancellationToken>()), Times.AtMostOnce);
    }

    [Fact]
    public async Task Handle_LogsOneInformationLine_WithCallerDaysAndExitCodes_ButNoOutput()
    {
        await _handler.Handle(new GetPlaudDiagnosticsRequest { Days = 14, FilesPageSize = 50 }, default);

        var info = _logs.Where(l => l.Level == LogLevel.Information).ToList();
        info.Should().ContainSingle();
        info[0].Message.Should().Contain("oid-1").And.Contain("client-app-1").And.Contain("14");
        _logs.Should().OnlyContain(l => !l.Message.Contains(IdA) && !l.Message.Contains("name(len"));
    }

    [Fact]
    public async Task Handle_PropagatesPlaudBusyException()
    {
        _client.Setup(c => c.RunRecentAsync(It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PlaudBusyException());

        var act = () => _handler.Handle(new GetPlaudDiagnosticsRequest { Days = 14, FilesPageSize = 50 }, default);

        await act.Should().ThrowAsync<PlaudBusyException>();
    }

    [Fact]
    public async Task Handle_IsReadOnly_NeverWritesToRepository()
    {
        await _handler.Handle(new GetPlaudDiagnosticsRequest { Days = 14, FilesPageSize = 50 }, default);

        _repository.Verify(r => r.AddAsync(It.IsAny<MeetingTranscript>(), It.IsAny<CancellationToken>()), Times.Never);
        _repository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
