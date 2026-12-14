using RabbitRDP;

namespace RabbitRDP.Tests;

public sealed class AutoReconnectCoordinatorTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private DateTime _now = Start;

    private AutoReconnectCoordinator Create(Func<bool> attempt) =>
        new(attempt, () => _now);

    [Fact]
    public void FirstAttemptRunsAfterInitialDelayAndSuccessStops()
    {
        var attempts = 0;
        var stopped = new List<AutoReconnectStopReason>();
        var coordinator = Create(() =>
        {
            attempts++;
            return true;
        });
        coordinator.Stopped += stopped.Add;

        coordinator.Start(TimeSpan.FromSeconds(30));
        Assert.True(coordinator.IsActive);
        Assert.False(coordinator.Snapshot.Attempting);
        Assert.Equal(1, coordinator.Snapshot.Attempt);
        Assert.Equal(30, coordinator.Snapshot.RemainingSeconds);

        _now += TimeSpan.FromMilliseconds(499);
        coordinator.Tick();
        Assert.Equal(0, attempts);

        _now += TimeSpan.FromMilliseconds(1);
        coordinator.Tick();
        Assert.Equal(1, attempts);
        Assert.True(coordinator.Snapshot.Attempting);
        Assert.Equal(30, coordinator.Snapshot.RemainingSeconds);

        coordinator.OnConnected();
        Assert.False(coordinator.IsActive);
        Assert.Equal([AutoReconnectStopReason.Connected], stopped);

        _now += TimeSpan.FromSeconds(10);
        coordinator.Tick();
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void FailedAttemptsRetryEveryThreeSecondsWithinWindow()
    {
        var attempts = 0;
        var coordinator = Create(() =>
        {
            attempts++;
            return true;
        });
        coordinator.Start(TimeSpan.FromSeconds(30));
        _now += TimeSpan.FromMilliseconds(500);
        coordinator.Tick();
        Assert.Equal(1, attempts);

        // the first attempt fails after one second
        _now += TimeSpan.FromSeconds(1);
        coordinator.OnAttemptFailed();
        Assert.True(coordinator.IsActive);
        Assert.False(coordinator.Snapshot.Attempting);
        Assert.Equal(2, coordinator.Snapshot.Attempt);

        _now += TimeSpan.FromSeconds(2.9);
        coordinator.Tick();
        Assert.Equal(1, attempts);

        _now += TimeSpan.FromSeconds(0.1);
        coordinator.Tick();
        Assert.Equal(2, attempts);
        Assert.True(coordinator.Snapshot.Attempting);
        Assert.Equal(2, coordinator.Snapshot.Attempt);

        // an attempt does not overlap with a new one while still in progress
        _now += TimeSpan.FromSeconds(10);
        coordinator.Tick();
        Assert.Equal(2, attempts);

        coordinator.OnConnected();
        Assert.False(coordinator.IsActive);
    }

    [Fact]
    public void WindowExpiresAfterDeadlineAndStopsRetrying()
    {
        var attempts = 0;
        var stopped = new List<AutoReconnectStopReason>();
        var coordinator = Create(() =>
        {
            attempts++;
            return true;
        });
        coordinator.Stopped += stopped.Add;

        coordinator.Start(TimeSpan.FromSeconds(30));
        _now += TimeSpan.FromMilliseconds(500);
        coordinator.Tick();
        Assert.Equal(1, attempts);

        // attempt fails near the end; the next retry would be after the deadline
        _now = Start + TimeSpan.FromSeconds(28);
        coordinator.OnAttemptFailed();
        Assert.True(coordinator.IsActive);

        _now = Start + TimeSpan.FromSeconds(30);
        coordinator.Tick();
        Assert.False(coordinator.IsActive);
        Assert.Equal(0, coordinator.Snapshot.RemainingSeconds);
        Assert.Equal([AutoReconnectStopReason.Expired], stopped);

        _now += TimeSpan.FromSeconds(10);
        coordinator.Tick();
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void AttemptInFlightAtDeadlineFinishesThenExpires()
    {
        var attempts = 0;
        var stopped = new List<AutoReconnectStopReason>();
        var coordinator = Create(() =>
        {
            attempts++;
            return true;
        });
        coordinator.Stopped += stopped.Add;

        coordinator.Start(TimeSpan.FromSeconds(5));
        _now += TimeSpan.FromMilliseconds(500);
        coordinator.Tick();
        Assert.Equal(1, attempts);

        _now += TimeSpan.FromSeconds(10);
        coordinator.Tick();
        Assert.True(coordinator.IsActive);
        Assert.True(coordinator.Snapshot.Attempting);
        Assert.Equal(0, coordinator.Snapshot.RemainingSeconds);
        Assert.Equal(1, attempts);

        coordinator.OnAttemptFailed();
        Assert.False(coordinator.IsActive);
        Assert.Equal([AutoReconnectStopReason.Expired], stopped);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void SynchronousStartFailureSchedulesNextAttempt()
    {
        var attempts = 0;
        var coordinator = Create(() =>
        {
            attempts++;
            return false;
        });

        coordinator.Start(TimeSpan.FromSeconds(30));
        _now += TimeSpan.FromMilliseconds(500);
        coordinator.Tick();
        Assert.Equal(1, attempts);
        Assert.True(coordinator.IsActive);
        Assert.False(coordinator.Snapshot.Attempting);
        Assert.Equal(2, coordinator.Snapshot.Attempt);

        _now += TimeSpan.FromSeconds(3);
        coordinator.Tick();
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void CancelStopsActiveWindow()
    {
        var attempts = 0;
        var stopped = new List<AutoReconnectStopReason>();
        var coordinator = Create(() =>
        {
            attempts++;
            return true;
        });
        coordinator.Stopped += stopped.Add;

        coordinator.Start(TimeSpan.FromSeconds(30));
        coordinator.Cancel();
        Assert.False(coordinator.IsActive);
        Assert.Equal([AutoReconnectStopReason.Cancelled], stopped);

        _now += TimeSpan.FromSeconds(10);
        coordinator.Tick();
        coordinator.OnAttemptFailed();
        Assert.Equal(0, attempts);
        Assert.Equal([AutoReconnectStopReason.Cancelled], stopped);
    }

    [Fact]
    public void AttemptRequestedAfterCancelDoesNothingAndStoppedFiresOnce()
    {
        var stopped = new List<AutoReconnectStopReason>();
        var coordinator = Create(() => true);
        coordinator.Stopped += stopped.Add;

        coordinator.Start(TimeSpan.FromSeconds(30));
        coordinator.Cancel();
        coordinator.Cancel();
        coordinator.OnConnected();
        Assert.Single(stopped);
    }
}
