using System.Globalization;

namespace Rdp.Shared;

/// <summary>Display unit for bitrate values.</summary>
public readonly record struct BitrateScale(string Unit, double Scale, int Decimals);

/// <summary>
/// Chooses a readable bitrate unit from the average value so low-traffic
/// sessions are not shown as "0.0 Mbit/s".
/// </summary>
public static class BitrateUnits
{
    public static BitrateScale ForAverage(double mbps)
    {
        if (mbps >= 1.0)
            return new BitrateScale("Mbit/s", 1.0, 1);
        if (mbps >= 0.001)
            return new BitrateScale("kbit/s", 1_000.0, 0);
        return new BitrateScale("bit/s", 1_000_000.0, 0);
    }

    public static string Format(double mbps, BitrateScale scale)
    {
        var value = mbps * scale.Scale;
        return value.ToString($"F{scale.Decimals}", CultureInfo.InvariantCulture) + " " + scale.Unit;
    }
}
