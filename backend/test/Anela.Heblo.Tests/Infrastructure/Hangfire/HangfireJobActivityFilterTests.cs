using System.Diagnostics;
using Anela.Heblo.API.Infrastructure.Hangfire;
using FluentAssertions;
using Hangfire;
using Hangfire.Common;
using Hangfire.Server;
using Hangfire.Storage;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Infrastructure.Hangfire;

public class HangfireJobActivityFilterTests
{
    private const string SourceName = "Anela.Heblo.Hangfire";
    private const string ActivityItemKey = "HangfireActivity";

    private readonly Mock<JobStorage> _storage = new();
    private readonly Mock<IStorageConnection> _connection = new();
    private readonly Mock<IJobCancellationToken> _cancellationToken = new();

    public static class SampleJob
    {
        public static void Run() { }
    }

    private PerformContext CreatePerformContext(string jobId = "job-42")
    {
        var job = Job.FromExpression(() => SampleJob.Run());
        var backgroundJob = new BackgroundJob(jobId, job, DateTime.UtcNow);
        return new PerformContext(_storage.Object, _connection.Object, backgroundJob, _cancellationToken.Object);
    }

    private static ActivityListener CreateListener(List<Activity> stopped)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => stopped.Add(activity),
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    [Fact]
    public void OnPerforming_WithActiveListener_StartsActivityWithJobTags()
    {
        // Arrange
        using var listener = CreateListener(new List<Activity>());
        var performContext = CreatePerformContext();
        var filter = new HangfireJobActivityFilter();

        // Act
        filter.OnPerforming(new PerformingContext(performContext));

        // Assert
        performContext.Items.Should().ContainKey(ActivityItemKey);
        var activity = performContext.Items[ActivityItemKey].Should().BeOfType<Activity>().Subject;
        activity.OperationName.Should().Be($"Hangfire.Job.{nameof(SampleJob)}");
        activity.Kind.Should().Be(ActivityKind.Internal);
        activity.Source.Name.Should().Be(SourceName);
        activity.GetTagItem("hangfire.job.id").Should().Be("job-42");
        activity.GetTagItem("hangfire.job.type").Should().Be(typeof(SampleJob).FullName);

        activity.Dispose();
    }

    [Fact]
    public void OnPerforming_WithNoListener_DoesNotThrowAndStoresNoActivity()
    {
        // Arrange
        var performContext = CreatePerformContext();
        var filter = new HangfireJobActivityFilter();

        // Act
        var act = () => filter.OnPerforming(new PerformingContext(performContext));

        // Assert
        act.Should().NotThrow();
        performContext.Items.Should().NotContainKey(ActivityItemKey);
    }

    [Fact]
    public void OnPerformed_WithoutException_StopsActivityWithUnsetStatus()
    {
        // Arrange
        var stopped = new List<Activity>();
        using var listener = CreateListener(stopped);
        var performContext = CreatePerformContext();
        var filter = new HangfireJobActivityFilter();
        filter.OnPerforming(new PerformingContext(performContext));
        var activity = (Activity)performContext.Items[ActivityItemKey];

        // Act
        filter.OnPerformed(new PerformedContext(performContext, result: null, canceled: false, exception: null));

        // Assert
        stopped.Should().ContainSingle().Which.Should().BeSameAs(activity);
        activity.Status.Should().Be(ActivityStatusCode.Unset);
        activity.Duration.Should().BeGreaterThanOrEqualTo(TimeSpan.Zero);
    }

    [Fact]
    public void OnPerformed_WithException_SetsErrorStatusAndStopsActivity()
    {
        // Arrange
        var stopped = new List<Activity>();
        using var listener = CreateListener(stopped);
        var performContext = CreatePerformContext();
        var filter = new HangfireJobActivityFilter();
        filter.OnPerforming(new PerformingContext(performContext));
        var activity = (Activity)performContext.Items[ActivityItemKey];
        var exception = new InvalidOperationException("job blew up");

        // Act
        filter.OnPerformed(new PerformedContext(performContext, result: null, canceled: false, exception: exception));

        // Assert
        stopped.Should().ContainSingle().Which.Should().BeSameAs(activity);
        activity.Status.Should().Be(ActivityStatusCode.Error);
        activity.StatusDescription.Should().Be("job blew up");
    }

    [Fact]
    public void OnPerformed_WithoutStoredActivity_DoesNotThrow()
    {
        // Arrange
        var performContext = CreatePerformContext();
        var filter = new HangfireJobActivityFilter();

        // Act
        var act = () => filter.OnPerformed(
            new PerformedContext(performContext, result: null, canceled: false, exception: new Exception("boom")));

        // Assert
        act.Should().NotThrow();
    }
}
