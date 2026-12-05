using Avalonia.Input;
using RabbitRDP.Avalonia;

namespace RabbitRDP.Avalonia.Tests;

/// <summary>
/// Guards the physical-key → PC set 1 scan-code table. A wrong byte here shows
/// up as a broken key on the remote side, so every group is checked explicitly.
/// </summary>
public sealed class KeyMapTests
{
    [Theory]
    // letters
    [InlineData(PhysicalKey.A, 0x1E, false)]
    [InlineData(PhysicalKey.Q, 0x10, false)]
    [InlineData(PhysicalKey.Z, 0x2C, false)]
    [InlineData(PhysicalKey.M, 0x32, false)]
    // digits and punctuation
    [InlineData(PhysicalKey.Digit1, 0x02, false)]
    [InlineData(PhysicalKey.Digit0, 0x0B, false)]
    [InlineData(PhysicalKey.Minus, 0x0C, false)]
    [InlineData(PhysicalKey.Equal, 0x0D, false)]
    [InlineData(PhysicalKey.Backquote, 0x29, false)]
    [InlineData(PhysicalKey.Backslash, 0x2B, false)]
    // function keys
    [InlineData(PhysicalKey.F1, 0x3B, false)]
    [InlineData(PhysicalKey.F10, 0x44, false)]
    [InlineData(PhysicalKey.F11, 0x57, false)]
    [InlineData(PhysicalKey.F12, 0x58, false)]
    // modifiers
    [InlineData(PhysicalKey.ShiftLeft, 0x2A, false)]
    [InlineData(PhysicalKey.ShiftRight, 0x36, false)]
    [InlineData(PhysicalKey.ControlLeft, 0x1D, false)]
    [InlineData(PhysicalKey.ControlRight, 0x1D, true)]
    [InlineData(PhysicalKey.AltLeft, 0x38, false)]
    [InlineData(PhysicalKey.AltRight, 0x38, true)]
    [InlineData(PhysicalKey.MetaLeft, 0x5B, true)]
    // numpad
    [InlineData(PhysicalKey.NumPad0, 0x52, false)]
    [InlineData(PhysicalKey.NumPad9, 0x49, false)]
    [InlineData(PhysicalKey.NumPadAdd, 0x4E, false)]
    [InlineData(PhysicalKey.NumPadSubtract, 0x4A, false)]
    [InlineData(PhysicalKey.NumPadMultiply, 0x37, false)]
    [InlineData(PhysicalKey.NumPadDivide, 0x35, true)]
    [InlineData(PhysicalKey.NumPadEnter, 0x1C, true)]
    [InlineData(PhysicalKey.NumPadDecimal, 0x53, false)]
    // navigation (extended)
    [InlineData(PhysicalKey.ArrowUp, 0x48, true)]
    [InlineData(PhysicalKey.ArrowLeft, 0x4B, true)]
    [InlineData(PhysicalKey.Home, 0x47, true)]
    [InlineData(PhysicalKey.End, 0x4F, true)]
    [InlineData(PhysicalKey.Delete, 0x53, true)]
    public void Maps_physical_keys(PhysicalKey key, int scan, bool extended)
    {
        Assert.True(KeyMap.TryMap(key, out var actualScan, out var actualExtended));
        Assert.Equal((ushort)scan, actualScan);
        Assert.Equal(extended, actualExtended);
    }

    [Fact]
    public void Every_letter_maps_to_its_row()
    {
        var expected = new (PhysicalKey Key, ushort Scan)[]
        {
            (PhysicalKey.Q, 0x10), (PhysicalKey.W, 0x11), (PhysicalKey.E, 0x12),
            (PhysicalKey.R, 0x13), (PhysicalKey.T, 0x14), (PhysicalKey.Y, 0x15),
            (PhysicalKey.U, 0x16), (PhysicalKey.I, 0x17), (PhysicalKey.O, 0x18),
            (PhysicalKey.P, 0x19), (PhysicalKey.A, 0x1E), (PhysicalKey.S, 0x1F),
            (PhysicalKey.D, 0x20), (PhysicalKey.F, 0x21), (PhysicalKey.G, 0x22),
            (PhysicalKey.H, 0x23), (PhysicalKey.J, 0x24), (PhysicalKey.K, 0x25),
            (PhysicalKey.L, 0x26), (PhysicalKey.Z, 0x2C), (PhysicalKey.X, 0x2D),
            (PhysicalKey.C, 0x2E), (PhysicalKey.V, 0x2F), (PhysicalKey.B, 0x30),
            (PhysicalKey.N, 0x31), (PhysicalKey.M, 0x32),
        };

        foreach (var (key, scan) in expected)
        {
            Assert.True(KeyMap.TryMap(key, out var actual, out var extended), key.ToString());
            Assert.Equal(scan, actual);
            Assert.False(extended);
        }
    }

    [Fact]
    public void Unknown_key_is_reported_as_unmapped()
    {
        Assert.False(KeyMap.TryMap(PhysicalKey.None, out var scan, out var extended));
        Assert.Equal(0, scan);
        Assert.False(extended);
    }
}
