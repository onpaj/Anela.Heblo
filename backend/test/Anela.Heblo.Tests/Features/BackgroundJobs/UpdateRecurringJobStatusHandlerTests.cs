using Anela.Heblo.Application.Features.BackgroundJobs.UseCases.UpdateRecurringJobStatus;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.Users;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;

namespace Anela.Heblo.Tests.Features.BackgroundJobs;

public class UpdateRecurringJobStatusHandlerTests
{
    private readonly Mock<ILogger<UpdateRecurringJobStatusHandler>> _loggerMock;
    private readonly Mock<IRecurringJobConfigurationRepository> _repositoryMock;
    private readonly Mock<ICurrentUserService> _currentUserServiceMock;
    private readonly Mock<TimeProvider> _timeProviderMock;
    private readonly UpdateRecurringJobStatusHandler _handler;

    private const string ValidJobName = "TestJob";
    private const string ValidDisplayName = "Test Job";
    private const string ValidDescription = "Test Description";
    private const string ValidCronExpression = "0 0 * * *";
    private const string ValidTimeZoneId = "Europe/Prague";

    // 2026-03-30 12:00 UTC — fixed reference time to avoid flakiness
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 3, 30, 12, 0, 0, TimeSpan.Zero);

    public UpdateRecurringJobStatusHandlerTests()
    {
        _loggerMock = new Mock<ILogger<UpdateRecurringJobStatusHandler>>();
        _repositoryMock = new Mock<IRecurringJobConfigurationRepository>();
        _currentUserServiceMock = new Mock<ICurrentUserService>();
        _timeProviderMock = new Mock<TimeProvider>();
        _timeProviderMock.Setup(tp => tp.GetUtcNow()).Returns(FixedUtcNow);

        _currentUserServiceMock
            .Setup(x => x.GetCurrentUser())
            .Returns(new CurrentUser("test-user-id", "Test User", "test@example.com", true));

        _handler = new UpdateRecurringJobStatusHandler(
            _loggerMock.Object,
            _repositoryMock.Object,
            _currentUserServiceMock.Object,
            _timeProviderMock.Object,
            new IRecurringJob[] { new FakeRecurringJob(ValidJobName, RecurringJobCategory.Finance) });
    }

    [Fact]
    public async Task Handle_Should_Return_NotFound_And_Not_Write_When_Job_Not_Registered()
    {
        var job = new RecurringJobConfiguration(
            "unregistered-job", ValidDisplayName, ValidDescription, ValidCronExpression, ValidTimeZoneId,
            false, "System", DateTime.UtcNow);
        _repositoryMock
            .Setup(r => r.GetByJobNameAsync("unregistered-job", It.IsAny<CancellationToken>()))
            .ReturnsAsync(job);

        var result = await _handler.Handle(
            new UpdateRecurringJobStatusRequest { JobName = "unregistered-job", IsEnabled = true },
            CancellationToken.None);

        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCodes.RecurringJobNotFound);
        job.IsEnabled.Should().BeFalse();
        _repositoryMock.Verify(r => r.UpdateAsync(It.IsAny<RecurringJobConfiguration>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_Should_Enable_Job_When_IsEnabled_Is_True()
    {
        // Arrange
        var request = new UpdateRecurringJobStatusRequest
        {
            JobName = ValidJobName,
            IsEnabled = true
        };

        var job = new RecurringJobConfiguration(
            ValidJobName,
            ValidDisplayName,
            ValidDescription,
            ValidCronExpression,
            ValidTimeZoneId,
            false,
            "System",
            DateTime.UtcNow);

        _repositoryMock
            .Setup(r => r.GetByJobNameAsync(ValidJobName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(job);

        _repositoryMock
            .Setup(r => r.UpdateAsync(It.IsAny<RecurringJobConfiguration>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await _handler.Handle(request, CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result.Success.Should().BeTrue();
        result.JobName.Should().Be(ValidJobName);
        result.IsEnabled.Should().BeTrue();
        result.LastModifiedBy.Should().Be("Test User");
        result.LastModifiedAt.Should().Be(FixedUtcNow.UtcDateTime);

        job.IsEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_Should_Disable_Job_When_IsEnabled_Is_False()
    {
        // Arrange
        var request = new UpdateRecurringJobStatusRequest
        {
            JobName = ValidJobName,
            IsEnabled = false
        };

        var job = new RecurringJobConfiguration(
            ValidJobName,
            ValidDisplayName,
            ValidDescription,
            ValidCronExpression,
            ValidTimeZoneId,
            true,
            "System",
            DateTime.UtcNow);

        _repositoryMock
            .Setup(r => r.GetByJobNameAsync(ValidJobName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(job);

        _repositoryMock
            .Setup(r => r.UpdateAsync(It.IsAny<RecurringJobConfiguration>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await _handler.Handle(request, CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result.Success.Should().BeTrue();
        result.JobName.Should().Be(ValidJobName);
        result.IsEnabled.Should().BeFalse();
        result.LastModifiedBy.Should().Be("Test User");

        job.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_Should_Return_Error_When_Job_Not_Found()
    {
        // Arrange
        var request = new UpdateRecurringJobStatusRequest
        {
            JobName = "NonExistentJob",
            IsEnabled = true
        };

        _repositoryMock
            .Setup(r => r.GetByJobNameAsync("NonExistentJob", It.IsAny<CancellationToken>()))
            .ReturnsAsync((RecurringJobConfiguration?)null);

        // Act
        var result = await _handler.Handle(request, CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCodes.RecurringJobNotFound);
        result.Params.Should().ContainKey("JobName");
        result.Params!["JobName"].Should().Be("NonExistentJob");
    }

    [Fact]
    public async Task Handle_Should_Call_Repository_UpdateAsync()
    {
        // Arrange
        var request = new UpdateRecurringJobStatusRequest
        {
            JobName = ValidJobName,
            IsEnabled = true
        };

        var job = new RecurringJobConfiguration(
            ValidJobName,
            ValidDisplayName,
            ValidDescription,
            ValidCronExpression,
            ValidTimeZoneId,
            false,
            "System",
            DateTime.UtcNow);

        _repositoryMock
            .Setup(r => r.GetByJobNameAsync(ValidJobName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(job);

        _repositoryMock
            .Setup(r => r.UpdateAsync(It.IsAny<RecurringJobConfiguration>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Act
        await _handler.Handle(request, CancellationToken.None);

        // Assert
        _repositoryMock.Verify(
            r => r.GetByJobNameAsync(ValidJobName, It.IsAny<CancellationToken>()),
            Times.Once);

        _repositoryMock.Verify(
            r => r.UpdateAsync(job, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_Should_Use_Current_User_For_ModifiedBy()
    {
        // Arrange
        var request = new UpdateRecurringJobStatusRequest
        {
            JobName = ValidJobName,
            IsEnabled = true
        };

        var job = new RecurringJobConfiguration(
            ValidJobName,
            ValidDisplayName,
            ValidDescription,
            ValidCronExpression,
            ValidTimeZoneId,
            false,
            "System",
            DateTime.UtcNow);

        _repositoryMock
            .Setup(r => r.GetByJobNameAsync(ValidJobName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(job);

        _repositoryMock
            .Setup(r => r.UpdateAsync(It.IsAny<RecurringJobConfiguration>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await _handler.Handle(request, CancellationToken.None);

        // Assert
        result.LastModifiedBy.Should().Be("Test User");
        job.LastModifiedBy.Should().Be("Test User");
    }

    [Fact]
    public async Task Handle_Should_Log_Information_Messages()
    {
        // Arrange
        var request = new UpdateRecurringJobStatusRequest
        {
            JobName = ValidJobName,
            IsEnabled = true
        };

        var job = new RecurringJobConfiguration(
            ValidJobName,
            ValidDisplayName,
            ValidDescription,
            ValidCronExpression,
            ValidTimeZoneId,
            false,
            "System",
            DateTime.UtcNow);

        _repositoryMock
            .Setup(r => r.GetByJobNameAsync(ValidJobName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(job);

        _repositoryMock
            .Setup(r => r.UpdateAsync(It.IsAny<RecurringJobConfiguration>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Act
        await _handler.Handle(request, CancellationToken.None);

        // Assert
        _loggerMock.Verify(
            x => x.Log(
                LogLevel.Information,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("Updating recurring job status")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);

        _loggerMock.Verify(
            x => x.Log(
                LogLevel.Information,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("status updated to")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_Should_Log_Warning_When_Job_Not_Found()
    {
        // Arrange
        var request = new UpdateRecurringJobStatusRequest
        {
            JobName = "NonExistentJob",
            IsEnabled = true
        };

        _repositoryMock
            .Setup(r => r.GetByJobNameAsync("NonExistentJob", It.IsAny<CancellationToken>()))
            .ReturnsAsync((RecurringJobConfiguration?)null);

        // Act
        await _handler.Handle(request, CancellationToken.None);

        // Assert
        _loggerMock.Verify(
            x => x.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("Recurring job not found")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_Should_Return_Error_When_Exception_Occurs()
    {
        // Arrange
        var request = new UpdateRecurringJobStatusRequest
        {
            JobName = ValidJobName,
            IsEnabled = true
        };

        var job = new RecurringJobConfiguration(
            ValidJobName,
            ValidDisplayName,
            ValidDescription,
            ValidCronExpression,
            ValidTimeZoneId,
            false,
            "System",
            DateTime.UtcNow);

        _repositoryMock
            .Setup(r => r.GetByJobNameAsync(ValidJobName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(job);

        _repositoryMock
            .Setup(r => r.UpdateAsync(It.IsAny<RecurringJobConfiguration>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Test exception"));

        // Act
        var result = await _handler.Handle(request, CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCodes.RecurringJobUpdateFailed);
        result.Params.Should().ContainKey("JobName");
        result.Params!["JobName"].Should().Be(ValidJobName);
        result.Params.Should().ContainKey("Message");
    }
}
