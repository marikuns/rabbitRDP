using System;
using Rdp.Shared;

namespace RabbitRDP;

/// <summary>UI snapshot of an active auto-reconnect window.</summary>
public readonly record struct AutoReconnectSnapshot(
    bool Active,
    bool Attempting,
    int Attempt,
    int RemainingSeconds,
    int WindowSeconds)
{
    public static AutoReconnectSnapshot Inactive => default;
}

public enum AutoReconnectStopReason
{
    Connected,
    Expired,
    Cancelled,
}

/// <summary>
/// Drives the Pro/VIP auto-reconnect countdown and retry schedule. It is
/// UI-agnostic: time comes from an injected clock and the actual connection
/// attempt is an injected callback, so the state machine is unit-testable.
/// All members are expected to be called on one thread (the UI thread).
/// </summary>
public sealed class AutoReconnectCoordinator
{
    public static readonly TimeSpan DefaultRetryInterval = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan DefaultInitialDelay = TimeSpan.FromMilliseconds(500);

    private readonly Func<bool> _attempt;
    private readonly Func<DateTime> _utcNow;
    private readonly TimeSpan _retryInterval;
    private readonly TimeSpan _initialDelay;

    private bool _active;
    private bool _attempting;
    private int _attemptsStarted;
    private int _windowSeconds;
    private DateTime _deadlineUtc;
    private DateTime _nextAttemptUtc;
    private AutoReconnectSnapshot _snapshot = AutoReconnectSnapshot.Inactive;

    public AutoReconnectCoordinator(Func<bool> attempt, Func<DateTime>? utcNow = null,
                                    TimeSpan? retryInterval = null,
                                    TimeSpan? initialDelay = null)
    {
        _attempt = attempt;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _retryInterval = retryInterval ?? DefaultRetryInterval;
        _initialDelay = initialDelay ?? DefaultInitialDelay;
    }

    /// <summary>Raised whenever the snapshot changes (including becoming inactive).</summary>
    public event Action? Changed;

    /// <summary>Raised once when an auto-reconnect session ends.</summary>
    public event Action<AutoReconnectStopReason>? Stopped;

    public AutoReconnectSnapshot Snapshot => _snapshot;
    public bool IsActive => _active;

    /// <summary>Starts a new reconnect window; the first attempt runs after the initial delay.</summary>
    public void Start(TimeSpan window)
    {
        var now = _utcNow();
        if (window <= TimeSpan.Zero)
            window = TimeSpan.FromSeconds(AutoReconnectPolicy.MinSeconds);

        _active = true;
        _attempting = false;
        _attemptsStarted = 0;
        _windowSeconds = Math.Max(1, (int)Math.Ceiling(window.TotalSeconds));
        _deadlineUtc = now + window;
        _nextAttemptUtc = now + _initialDelay;
        UpdateSnapshot(now);
    }

    /// <summary>Starts a due attempt and refreshes the countdown; call periodically.</summary>
    public void Tick()
    {
        if (!_active)
            return;

        var now = _utcNow();
        if (!_attempting && now >= _deadlineUtc)
        {
            Stop(AutoReconnectStopReason.Expired, now);
            return;
        }

        if (!_attempting && now >= _nextAttemptUtc)
        {
            _attempting = true;
            _attemptsStarted++;
            UpdateSnapshot(now);

            bool started;
            try
            {
                started = _attempt();
            }
            catch (Exception ex)
            {
                Log.WriteRaw("ERROR", $"auto-reconnect: attempt threw: {ex.Message}");
                started = false;
            }

            if (!started)
                OnAttemptFailed();
            return;
        }

        UpdateSnapshot(now);
    }

    /// <summary>Reports a successful connection; ends the window.</summary>
    public void OnConnected()
    {
        if (!_active)
            return;
        Stop(AutoReconnectStopReason.Connected, _utcNow());
    }

    /// <summary>Reports a failed attempt and schedules the next one while time remains.</summary>
    public void OnAttemptFailed()
    {
        if (!_active || !_attempting)
            return;

        var now = _utcNow();
        if (now >= _deadlineUtc)
        {
            Stop(AutoReconnectStopReason.Expired, now);
            return;
        }

        _attempting = false;
        _nextAttemptUtc = now + _retryInterval;
        UpdateSnapshot(now);
    }

    /// <summary>Cancels the window (user action, license downgrade, profile switch, etc.).</summary>
    public void Cancel()
    {
        if (!_active)
            return;
        Stop(AutoReconnectStopReason.Cancelled, _utcNow());
    }

    private void Stop(AutoReconnectStopReason reason, DateTime now)
    {
        _active = false;
        _attempting = false;
        UpdateSnapshot(now);
        Stopped?.Invoke(reason);
    }

    private void UpdateSnapshot(DateTime now)
    {
        AutoReconnectSnapshot next;
        if (!_active)
        {
            next = AutoReconnectSnapshot.Inactive;
        }
        else
        {
            var remaining = Math.Max(0, (int)Math.Ceiling((_deadlineUtc - now).TotalSeconds));
            // While waiting for the first attempt the upcoming attempt number is 1.
            var attempt = _attempting ? Math.Max(1, _attemptsStarted) : _attemptsStarted + 1;
            next = new AutoReconnectSnapshot(true, _attempting, attempt, remaining, _windowSeconds);
        }

        if (next == _snapshot)
            return;

        _snapshot = next;
        Changed?.Invoke();
    }
}
