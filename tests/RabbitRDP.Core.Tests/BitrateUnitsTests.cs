using Rdp.Shared;

namespace RabbitRDP.Core.Tests;

public sealed class BitrateUnitsTests
{
    [Theory]
    [InlineData(2.5, "Mbit/s", "2.5 Mbit/s")]
    [InlineData(1.0, "Mbit/s", "1.0 Mbit/s")]
    [InlineData(0.5, "kbit/s", "500 kbit/s")]
    [InlineData(0.005, "kbit/s", "5 kbit/s")]
    [InlineData(0.0005, "bit/s", "500 bit/s")]
    public void PicksReadableUnitForAverage(double averageMbps, string unit, string formatted)
    {
        var scale = BitrateUnits.ForAverage(averageMbps);

        Assert.Equal(unit, scale.Unit);
        Assert.Equal(formatted, BitrateUnits.Format(averageMbps, scale));
    }

    [Fact]
    public void EffectiveBytesPrefersGraphicsWhenTransportCounterLags()
    {
        var metrics = new ConnectionMetrics(0, 0, 100, 0, 0, true, 0, 5_000);

        Assert.Equal(5_000, metrics.EffectiveBytesReceived);
    }
}
