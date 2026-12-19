using System.Diagnostics;
using Anela.Heblo.Adapters.ShoptetApi.Analytics;
using FluentAssertions;
using Xunit;

namespace Anela.Heblo.Adapters.Shoptet.Tests.Analytics;

public class ShoptetApiThrottleTests
{
    [Fact]
    public async Task WaitAsync_spaces_consecutive_calls_by_the_configured_interval()
    {
        // Arrange — 20 req/s so the test stays fast; the production setting is ~3.
        var throttle = new ShoptetApiThrottle(requestsPerSecond: 20);
        var stopwatch = Stopwatch.StartNew();

        // Act — the first call goes through immediately, the next four are paced.
        for (var i = 0; i < 5; i++)
            await throttle.WaitAsync(CancellationToken.None);

        // Assert — four intervals of 50 ms, with slack for timer resolution.
        stopwatch.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(150));
    }

    [Fact]
    public async Task Penalize_pushes_the_next_slot_out()
    {
        // Arrange — this is what a 429 does: everything queued behind the throttle backs off.
        var throttle = new ShoptetApiThrottle(requestsPerSecond: 1000);
        await throttle.WaitAsync(CancellationToken.None);

        throttle.Penalize(TimeSpan.FromMilliseconds(200));
        var stopwatch = Stopwatch.StartNew();

        // Act
        await throttle.WaitAsync(CancellationToken.None);

        // Assert
        stopwatch.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(150));
    }

    [Fact]
    public async Task Penalize_never_shortens_an_existing_back_off()
    {
        // Arrange
        var throttle = new ShoptetApiThrottle(requestsPerSecond: 1000);
        throttle.Penalize(TimeSpan.FromMilliseconds(300));

        // Act — a shorter penalty arriving afterwards must not undo the longer one.
        throttle.Penalize(TimeSpan.FromMilliseconds(10));
        var stopwatch = Stopwatch.StartNew();
        await throttle.WaitAsync(CancellationToken.None);

        // Assert
        stopwatch.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(200));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-0.5)]
    public void Constructor_rejects_a_non_positive_rate(double requestsPerSecond)
    {
        var act = () => new ShoptetApiThrottle(requestsPerSecond);

        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("requestsPerSecond");
    }

    [Fact]
    public async Task Penalize_with_an_already_elapsed_deadline_does_not_delay_the_next_call()
    {
        // Arrange — a back-off whose deadline is in the past must be a no-op.
        var throttle = new ShoptetApiThrottle(requestsPerSecond: 1000);
        throttle.Penalize(TimeSpan.FromSeconds(-1));
        var stopwatch = Stopwatch.StartNew();

        // Act
        await throttle.WaitAsync(CancellationToken.None);

        // Assert
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public async Task Penalize_shorter_than_the_claimed_slot_does_not_pull_it_earlier()
    {
        // Arrange — 2 req/s: the first call claims a slot 500 ms out.
        var throttle = new ShoptetApiThrottle(requestsPerSecond: 2);
        await throttle.WaitAsync(CancellationToken.None);

        // Act — a penalty ending before the claimed slot must leave the slot alone.
        throttle.Penalize(TimeSpan.FromMilliseconds(10));
        var stopwatch = Stopwatch.StartNew();
        await throttle.WaitAsync(CancellationToken.None);

        // Assert — still paced by the full interval, not the 10 ms penalty.
        stopwatch.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(400));
    }

    [Fact]
    public async Task Penalize_longer_than_one_interval_wins_over_the_claimed_slot()
    {
        // Arrange — 5 req/s: the first call claims a slot 200 ms out.
        var throttle = new ShoptetApiThrottle(requestsPerSecond: 5);
        await throttle.WaitAsync(CancellationToken.None);

        // Act — the 429 back-off reaches well past that slot.
        throttle.Penalize(TimeSpan.FromMilliseconds(600));
        var stopwatch = Stopwatch.StartNew();
        await throttle.WaitAsync(CancellationToken.None);

        // Assert — waits for the penalty deadline, not just one interval.
        stopwatch.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public async Task Penalize_arriving_while_a_caller_is_parked_extends_its_wait()
    {
        // Arrange — 5 req/s: the first call claims a slot 200 ms out, so the second call parks.
        var throttle = new ShoptetApiThrottle(requestsPerSecond: 5);
        await throttle.WaitAsync(CancellationToken.None);
        var stopwatch = Stopwatch.StartNew();
        var parked = throttle.WaitAsync(CancellationToken.None);

        // Act — a 429 on another in-flight request lands while the caller is asleep.
        await Task.Delay(50);
        parked.IsCompleted.Should().BeFalse("the caller should still be waiting for its slot");
        throttle.Penalize(TimeSpan.FromMilliseconds(500));
        await parked;

        // Assert — the caller re-read the slot after waking instead of using the value it
        // read before sleeping (~200 ms), so it honoured the ~550 ms penalty deadline.
        stopwatch.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(450));
    }

    [Fact]
    public async Task WaitAsync_cancelled_while_parked_throws_and_releases_the_gate()
    {
        // Arrange — 1 req/s: the second call would park for a full second.
        var throttle = new ShoptetApiThrottle(requestsPerSecond: 1);
        await throttle.WaitAsync(CancellationToken.None);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        // Act
        var act = () => throttle.WaitAsync(cts.Token);

        // Assert — cancellation surfaces, and the gate is free for the next caller.
        await act.Should().ThrowAsync<OperationCanceledException>();
        var next = throttle.WaitAsync(CancellationToken.None);
        await next.WaitAsync(TimeSpan.FromSeconds(5));
        next.IsCompletedSuccessfully.Should().BeTrue();
    }
}
