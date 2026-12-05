using Avalonia.Media;

namespace RabbitRDP.Avalonia;

/// <summary>One saved machine rendered in the connections list.</summary>
public sealed class ConnectionRow
{
    public required ConnectionProfile Profile { get; init; }
    public required string Name { get; init; }
    public required string Details { get; init; }
    public required string User { get; init; }
    public required string Initial { get; init; }
    public required IBrush AvatarBrush { get; init; }
    public required bool IsActive { get; init; }
}
