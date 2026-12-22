using Anela.Heblo.Application.Features.BackgroundJobs.Contracts;
using Anela.Heblo.Application.Features.BackgroundJobs.UseCases.GetRecurringJobsList;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using AutoMapper;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;

namespace Anela.Heblo.Tests.Features.BackgroundJobs;

public class GetRecurringJobsListHandlerTests
{
    private readonly Mock<IRecurringJobConfigurationRepository> _repositoryMock;
    private readonly Mock<IMapper> _mapperMock;
    private readonly Mock<ILogger<GetRecurringJobsListHandler>> _loggerMock;
    private readonly Mock<TimeProvider> _timeProviderMock;
    private readonly List<IRecurringJob> _discoveredJobs;
    private readonly GetRecurringJobsListHandler _handler;

    // Fixed reference time used in all tests to avoid flakiness
    private static readonly DateTimeOffset FixedUtcNow = new DateTimeOffset(2026, 3, 30, 12, 0, 0, TimeSpan.Zero);

    public GetRecurringJobsListHandlerTests()
    {
        _repositoryMock = new Mock<IRecurringJobConfigurationRepository>();
        _mapperMock = new Mock<IMapper>();
        _loggerMock = new Mock<ILogger<GetRecurringJobsListHandler>>();
        _timeProviderMock = new Mock<TimeProvider>();
        _timeProviderMock.Setup(tp => tp.GetUtcNow()).Returns(FixedUtcNow);
        _discoveredJobs = new List<IRecurringJob>();
        _handler = new GetRecurringJobsListHandler(
            _repositoryMock.Object,
            _mapperMock.Object,
            _loggerMock.Object,
            _timeProviderMock.Object,
            _discoveredJobs);
    }

    /// <summary>
    /// Builds a handler that sees the supplied job implementations. The category lookup is
    /// built once at construction time, so jobs must be known before the handler is created.
    /// </summary>
    private GetRecurringJobsListHandler CreateHandlerWith(params IRecurringJob[] discoveredJobs) =>
        new(_repositoryMock.Object, _mapperMock.Object, _loggerMock.Object, _timeProviderMock.Object, discoveredJobs);

    [Fact]
    public async Task Handle_Should_Return_All_Jobs_From_Repository()
    {
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("Job1", "Display 1", "Description 1", "0 0 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow),
            new RecurringJobConfiguration("Job2", "Display 2", "Description 2", "0 1 * * *", "Europe/Prague", false, "User2", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "Job1", DisplayName = "Display 1", Description = "Description 1", CronExpression = "0 0 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true, LastModifiedBy = "User1" },
            new RecurringJobDto { JobName = "Job2", DisplayName = "Display 2", Description = "Description 2", CronExpression = "0 1 * * *", TimeZoneId = "Europe/Prague", IsEnabled = false, LastModifiedBy = "User2" }
        };
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        var result = await _handler.Handle(request, CancellationToken.None);

        result.Should().NotBeNull();
        result.Success.Should().BeTrue();
        result.Jobs.Should().HaveCount(2);
        result.Jobs[0].JobName.Should().Be("Job1");
        result.Jobs[1].JobName.Should().Be("Job2");
    }

    [Fact]
    public async Task Handle_Should_Return_Empty_List_When_No_Jobs_Exist()
    {
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>();
        var jobDtos = new List<RecurringJobDto>();
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        var result = await _handler.Handle(request, CancellationToken.None);

        result.Should().NotBeNull();
        result.Success.Should().BeTrue();
        result.Jobs.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_Should_Call_Repository_GetAllAsync()
    {
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>();
        var jobDtos = new List<RecurringJobDto>();
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        await _handler.Handle(request, CancellationToken.None);

        _repositoryMock.Verify(r => r.GetAllAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_Should_Map_Entities_To_Dtos()
    {
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("Job1", "Display 1", "Description 1", "0 0 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>();
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        await _handler.Handle(request, CancellationToken.None);

        _mapperMock.Verify(m => m.Map<List<RecurringJobDto>>(jobs), Times.Once);
    }

    [Fact]
    public async Task Handle_Should_Log_Information_Messages()
    {
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("Job1", "Display 1", "Description 1", "0 0 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "Job1", CronExpression = "0 0 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true }
        };
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        await _handler.Handle(request, CancellationToken.None);

        _loggerMock.Verify(
            x => x.Log(LogLevel.Information, It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("Getting recurring jobs list")),
                It.IsAny<Exception>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
        _loggerMock.Verify(
            x => x.Log(LogLevel.Information, It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("Retrieved") && v.ToString()!.Contains("recurring jobs")),
                It.IsAny<Exception>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_WhenJobIsEnabled_SetsNextRunAtToFutureUtcDateTime()
    {
        // Fixed time is 2026-03-30 12:00:00 UTC = 14:00 CEST (UTC+2, DST already in effect)
        // cron "0 13 * * *" fires at 13:00 Prague; next occurrence after 14:00 Prague is 2026-03-31 13:00 CEST = 11:00 UTC
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("Job1", "Display 1", "Desc", "0 13 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "Job1", CronExpression = "0 13 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true }
        };
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        var result = await _handler.Handle(request, CancellationToken.None);

        var expectedNextRun = new DateTime(2026, 3, 31, 11, 0, 0, DateTimeKind.Utc);
        result.Jobs[0].NextRunAt.Should().Be(expectedNextRun);
        result.Jobs[0].NextRunAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public async Task Handle_WhenJobIsDisabled_SetsNextRunAtToNull()
    {
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("Job2", "Display 2", "Desc", "0 13 * * *", "Europe/Prague", false, "User1", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "Job2", CronExpression = "0 13 * * *", IsEnabled = false }
        };
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        var result = await _handler.Handle(request, CancellationToken.None);

        result.Jobs[0].NextRunAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_MixedEnabledDisabled_SetsNextRunAtCorrectly()
    {
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("Job1", "Display 1", "Desc", "0 13 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow),
            new RecurringJobConfiguration("Job2", "Display 2", "Desc", "0 3 * * *", "Europe/Prague", false, "User2", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "Job1", CronExpression = "0 13 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true },
            new RecurringJobDto { JobName = "Job2", CronExpression = "0 3 * * *", TimeZoneId = "Europe/Prague", IsEnabled = false }
        };
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        var result = await _handler.Handle(request, CancellationToken.None);

        result.Jobs[0].NextRunAt.Should().Be(new DateTime(2026, 3, 31, 11, 0, 0, DateTimeKind.Utc));
        result.Jobs[0].NextRunAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
        result.Jobs[1].NextRunAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenJobHasNonDefaultTimeZone_NextRunAtDiffersFromDefaultTimeZone()
    {
        // Fixed time is 2026-03-30 12:00:00 UTC. Same cron "0 13 * * *" evaluated in two different
        // per-job timezones must produce two different NextRunAt values, proving the handler passes
        // dto.TimeZoneId into the calculator instead of relying on a hardcoded default.
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("Job1", "Display 1", "Desc", "0 13 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow),
            new RecurringJobConfiguration("Job2", "Display 2", "Desc", "0 13 * * *", "America/New_York", true, "User2", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "Job1", CronExpression = "0 13 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true },
            new RecurringJobDto { JobName = "Job2", CronExpression = "0 13 * * *", TimeZoneId = "America/New_York", IsEnabled = true }
        };
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        var result = await _handler.Handle(request, CancellationToken.None);

        // Europe/Prague: 13:00 CEST next occurrence after 14:00 local = 2026-03-31 13:00 CEST = 11:00 UTC
        result.Jobs[0].NextRunAt.Should().Be(new DateTime(2026, 3, 31, 11, 0, 0, DateTimeKind.Utc));
        // America/New_York (EDT, UTC-4): 08:00 local now, next occurrence 13:00 EDT same day = 17:00 UTC
        result.Jobs[1].NextRunAt.Should().Be(new DateTime(2026, 3, 30, 17, 0, 0, DateTimeKind.Utc));
        result.Jobs[0].NextRunAt.Should().NotBe(result.Jobs[1].NextRunAt);
    }

    [Fact]
    public async Task Handle_WhenCronExpressionIsInvalid_SetsNextRunAtToNullAndLogsWarning()
    {
        // Arrange — "99 99 * * *" has the field count of a valid 5-field CRON expression (so it
        // passes RecurringJobConfiguration's own structural ValidateCronFormat check at construction),
        // but 99 is out of range for both the minute and hour fields, so CrontabSchedule.Parse still throws.
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("Job1", "Display 1", "Desc", "99 99 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "Job1", CronExpression = "99 99 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true }
        };
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        // Act
        var result = await _handler.Handle(request, CancellationToken.None);

        // Assert — fallback to null, not an exception
        result.Jobs[0].NextRunAt.Should().BeNull();

        // Warning logged with job name and expression
        _loggerMock.Verify(
            x => x.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) =>
                    v.ToString()!.Contains("99 99 * * *") &&
                    v.ToString()!.Contains("Job1")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_WhenJobIsEnabled_NextRunAt_UsesEuropePragueTimezone_Summer()
    {
        // "now" is 2026-04-29 12:00 UTC = 14:00 CEST (UTC+2)
        // cron "15 4 * * *" fires at 04:15 Prague, next occurrence after 14:00 is next day 04:15 CEST = 02:15 UTC
        var summerTimeProvider = new Mock<TimeProvider>();
        summerTimeProvider.Setup(tp => tp.GetUtcNow())
            .Returns(new DateTimeOffset(2026, 4, 29, 12, 0, 0, TimeSpan.Zero));
        var handler = new GetRecurringJobsListHandler(
            _repositoryMock.Object, _mapperMock.Object, _loggerMock.Object, summerTimeProvider.Object, _discoveredJobs);

        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("czk-import", "CZK Import", "Desc", "15 4 * * *", "Europe/Prague", true, "System", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "czk-import", CronExpression = "15 4 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true }
        };
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        var result = await handler.Handle(request, CancellationToken.None);

        // 04:15 Prague CEST = 02:15 UTC
        result.Jobs[0].NextRunAt.Should().Be(new DateTime(2026, 4, 30, 2, 15, 0, DateTimeKind.Utc));
        result.Jobs[0].NextRunAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public async Task Handle_WhenJobIsEnabled_NextRunAt_UsesEuropePragueTimezone_Winter()
    {
        // "now" is 2026-01-15 12:00 UTC = 13:00 CET (UTC+1)
        // cron "15 4 * * *" fires at 04:15 Prague CET, next occurrence after 13:00 is next day 04:15 CET = 03:15 UTC
        var winterTimeProvider = new Mock<TimeProvider>();
        winterTimeProvider.Setup(tp => tp.GetUtcNow())
            .Returns(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero));
        var handler = new GetRecurringJobsListHandler(
            _repositoryMock.Object, _mapperMock.Object, _loggerMock.Object, winterTimeProvider.Object, _discoveredJobs);

        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("czk-import", "CZK Import", "Desc", "15 4 * * *", "Europe/Prague", true, "System", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "czk-import", CronExpression = "15 4 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true }
        };
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        var result = await handler.Handle(request, CancellationToken.None);

        // 04:15 Prague CET = 03:15 UTC
        result.Jobs[0].NextRunAt.Should().Be(new DateTime(2026, 1, 16, 3, 15, 0, DateTimeKind.Utc));
        result.Jobs[0].NextRunAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public async Task Handle_WhenCronExpressionIsInvalid_SetsNextRunAtToNull_DoesNotThrow()
    {
        // Arrange — "60 60 * * *" has the field count of a valid 5-field CRON expression (so it
        // passes RecurringJobConfiguration's own structural ValidateCronFormat check at construction),
        // but 60 is out of range for both the minute and hour fields, so CrontabSchedule.Parse still throws.
        // The TimeZoneNotFoundException catch is defensive; the CrontabException is what fires here
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("Job1", "Display 1", "Desc", "60 60 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "Job1", CronExpression = "60 60 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true }
        };
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        // Act — must not throw
        var result = await _handler.Handle(request, CancellationToken.None);

        // Assert
        result.Jobs[0].NextRunAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_Should_Stamp_Category_From_Discovered_Job_Metadata()
    {
        // Arrange
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("daily-invoice-dqt", "DQT", "Desc", "0 0 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "daily-invoice-dqt", CronExpression = "0 0 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true }
        };
        var handler = CreateHandlerWith(new FakeRecurringJob("daily-invoice-dqt", RecurringJobCategory.DataQuality));
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        result.Jobs[0].Category.Should().Be(RecurringJobCategory.DataQuality);
    }

    [Fact]
    public async Task Handle_Should_Return_Uncategorized_When_Job_Has_No_Implementation_In_Code()
    {
        // Arrange - a stored configuration whose job class was removed from the codebase
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("removed-job", "Removed", "Desc", "0 0 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "removed-job", CronExpression = "0 0 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true }
        };
        var handler = CreateHandlerWith(new FakeRecurringJob("some-other-job", RecurringJobCategory.Finance));
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        // Act
        var result = await handler.Handle(request, CancellationToken.None);

        // Assert
        result.Jobs[0].Category.Should().Be(RecurringJobCategory.Uncategorized);
    }

    [Fact]
    public async Task Handle_Should_Set_IsRegistered_Per_Discovered_Implementation()
    {
        var request = new GetRecurringJobsListRequest();
        var jobs = new List<RecurringJobConfiguration>
        {
            new RecurringJobConfiguration("registered-job", "R", "Desc", "0 0 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow),
            new RecurringJobConfiguration("removed-job", "X", "Desc", "0 0 * * *", "Europe/Prague", true, "User1", DateTime.UtcNow)
        };
        var jobDtos = new List<RecurringJobDto>
        {
            new RecurringJobDto { JobName = "registered-job", CronExpression = "0 0 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true },
            new RecurringJobDto { JobName = "removed-job", CronExpression = "0 0 * * *", TimeZoneId = "Europe/Prague", IsEnabled = true }
        };
        var handler = CreateHandlerWith(new FakeRecurringJob("registered-job", RecurringJobCategory.Finance));
        _repositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jobs);
        _mapperMock.Setup(m => m.Map<List<RecurringJobDto>>(jobs)).Returns(jobDtos);

        var result = await handler.Handle(request, CancellationToken.None);

        result.Jobs.Single(j => j.JobName == "registered-job").IsRegistered.Should().BeTrue();
        result.Jobs.Single(j => j.JobName == "removed-job").IsRegistered.Should().BeFalse();
    }
}
