namespace RabbitRDP.Avalonia;

/// <summary>One pointer update received from the native shim.</summary>
internal readonly record struct CursorUpdate(
    int Kind, int Width, int Height, int HotX, int HotY, ulong Hash, byte[]? Bgra);

internal static class CursorHash
{
    public static ulong Compute(byte[] data)
    {
        var hash = 1469598103934665603UL;
        foreach (var value in data)
        {
            hash ^= value;
            hash *= 1099511628211UL;
        }
        return hash;
    }
}
