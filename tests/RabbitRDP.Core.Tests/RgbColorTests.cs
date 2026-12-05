using RabbitRDP;

namespace RabbitRDP.Core.Tests;

public sealed class RgbColorTests
{
    [Theory]
    [InlineData("#FF3B30", 0xFFFF3B30u)]
    [InlineData("#80FF3B30", 0x80FF3B30u)]
    [InlineData("#F00", 0xFFFF0000u)]
    public void ParsesHex(string text, uint expected) =>
        Assert.Equal(expected, RgbColor.Parse(text, RgbColor.Black).ToArgb());

    [Fact]
    public void ParsesNamedColor() =>
        Assert.Equal(0xFFFF0000u, RgbColor.Parse(" red ", RgbColor.Black).ToArgb());

    [Fact]
    public void FallsBackOnInvalidInput() =>
        Assert.Equal(RgbColor.Blue, RgbColor.Parse("#12", RgbColor.Blue));
}
