using Avalonia.Controls;
using RabbitRDP.Updates;

namespace RabbitRDP;

/// <summary>
/// Static access point for the connection window's update badge.
/// Mirrors the existing <see cref="Licensing.LicenseRuntime"/> pattern.
/// </summary>
public static class UpdateRuntime
{
    private static UpdateCoordinator? _current;

    public static event Action? Changed;

    public static UpdateSnapshot Snapshot => _current?.Snapshot ?? UpdateSnapshot.Hidden;
    public static bool IsInitialized => _current is not null;

    public static void Initialize(UpdateCoordinator coordinator)
    {
        if (_current is not null)
            _current.Changed -= OnCoordinatorChanged;

        _current = coordinator;
        _current.Changed += OnCoordinatorChanged;
    }

    public static Task RequestUpdateAsync(Window? owner) =>
        _current?.RequestUpdateAsync(owner) ?? Task.CompletedTask;

    public static void Refresh() => _current?.RefreshEligibility();

    public static void Shutdown() => _current?.Shutdown();

    /// <summary>Test helper: detach the current coordinator.</summary>
    public static void Reset()
    {
        if (_current is not null)
            _current.Changed -= OnCoordinatorChanged;
        _current = null;
    }

    private static void OnCoordinatorChanged() => Changed?.Invoke();
}
