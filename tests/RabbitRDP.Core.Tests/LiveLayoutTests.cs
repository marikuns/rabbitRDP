using RabbitRDP;

namespace RabbitRDP.Core.Tests;

public sealed class LiveLayoutTests
{
    private static MonitorLayout Monitor(int x, int y, int w, int h, bool primary = false) =>
        new(x, y, w, h, primary);

    [Fact]
    public void SameLayoutComparesOrderSizeAndPrimary()
    {
        var a = new List<MonitorLayout> { Monitor(0, 0, 1920, 1080, true) };
        var b = new List<MonitorLayout> { Monitor(0, 0, 1920, 1080, true) };
        var c = new List<MonitorLayout> { Monitor(0, 0, 1920, 1080, false) };

        Assert.True(LiveLayout.SameLayout(a, b));
        Assert.False(LiveLayout.SameLayout(a, c));
        Assert.False(LiveLayout.SameLayout(a, null));
    }

    [Fact]
    public void BoundsUsesRightAndBottomEdges()
    {
        var monitors = new List<MonitorLayout>
        {
            Monitor(0, 0, 1920, 1080, true),
            Monitor(1920, 120, 1280, 1024),
        };

        var (width, height) = LiveLayout.Bounds(monitors);

        Assert.Equal(3200, width);
        Assert.Equal(1144, height);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void IsValidRejectsNonPositiveSizes(int width)
    {
        var monitors = new List<MonitorLayout> { Monitor(0, 0, width, 1080, true) };

        Assert.False(LiveLayout.IsValid(monitors, out var error));
        Assert.Equal("size", error);
    }

    [Fact]
    public void IsValidRequiresPrimaryMonitor()
    {
        var monitors = new List<MonitorLayout> { Monitor(0, 0, 1920, 1080) };

        Assert.False(LiveLayout.IsValid(monitors, out var error));
        Assert.Equal("primary", error);
    }

    [Fact]
    public void IsValidAcceptsTwoMonitors()
    {
        var monitors = new List<MonitorLayout>
        {
            Monitor(0, 0, 1920, 1080, true),
            Monitor(1920, 0, 1920, 1080),
        };

        Assert.True(LiveLayout.IsValid(monitors, out var error));
        Assert.Equal("", error);
    }

    [Fact]
    public void IsValidRejectsLayoutWithGaps()
    {
        var monitors = new List<MonitorLayout>
        {
            Monitor(0, 0, 1920, 1080, true),
            Monitor(1922, 0, 1920, 1080),
        };

        Assert.False(LiveLayout.IsValid(monitors, out var error));
        Assert.Equal("gap", error);
        Assert.False(LiveLayout.IsContiguous(monitors));
    }

    [Fact]
    public void NormalizeLayoutClosesSmallGaps()
    {
        var monitors = new List<MonitorLayout>
        {
            Monitor(0, 164, 1918, 1078),
            Monitor(1920, 0, 2558, 1438, true),
        };

        var normalized = ConfigLoader.NormalizeLayout(monitors);

        Assert.True(LiveLayout.IsContiguous(normalized));
        Assert.True(LiveLayout.IsValid(normalized, out var error));
        Assert.Equal("", error);
        Assert.Equal(4476, LiveLayout.Bounds(normalized).Width);
    }

    [Fact]
    public void NormalizeLayoutCompactsOverlappingLayout()
    {
        var monitors = new List<MonitorLayout>
        {
            Monitor(0, 0, 1920, 1080, true),
            Monitor(1000, 500, 1280, 1024),
        };

        var normalized = ConfigLoader.NormalizeLayout(monitors);

        Assert.True(LiveLayout.IsContiguous(normalized));
        Assert.True(LiveLayout.IsValid(normalized, out var error));
        Assert.Equal("", error);
    }

    [Fact]
    public void IsValidRejectsDesktopBeyondLimit()
    {
        var monitors = new List<MonitorLayout>
        {
            Monitor(0, 0, 8192, 1080, true),
            Monitor(8192, 0, 200, 200),
        };

        Assert.False(LiveLayout.IsValid(monitors, out var error));
        Assert.Equal("desktop", error);
    }

    [Fact]
    public void ToNativeFlattensSixIntsPerMonitor()
    {
        var monitors = new List<MonitorLayout>
        {
            Monitor(10, 20, 1920, 1080, true),
            Monitor(1930, 20, 1280, 1024),
        };

        var data = LiveLayout.ToNative(monitors);

        Assert.Equal(12, data.Length);
        Assert.Equal(new[] { 10, 20, 1920, 1080, 1, 0 }, data[..6]);
        Assert.Equal(new[] { 1930, 20, 1280, 1024, 0, 1 }, data[6..]);
    }

    [Fact]
    public void RequiresReconnectIgnoresLayoutAndWindowGeometry()
    {
        var current = new ConnectionProfile
        {
            Host = "rdp.example",
            MonitorsMode = "auto",
            WindowLayouts = new List<WindowLayoutState> { new() { Width = 800 } },
        };
        var updated = new ConnectionProfile
        {
            Host = "rdp.example",
            MonitorsMode = "custom",
            CustomMonitors = new List<MonitorLayout> { Monitor(0, 0, 1920, 1080, true) },
            WindowLayouts = new List<WindowLayoutState> { new() { Width = 1200 } },
        };

        Assert.False(ConfigLoader.RequiresReconnect(current, updated));
    }

    [Theory]
    [InlineData("audio")]
    [InlineData("clipboard")]
    [InlineData("udp")]
    [InlineData("gfx")]
    [InlineData("depth")]
    [InlineData("quality")]
    public void RequiresReconnectDetectsConnectionTimeChanges(string field)
    {
        var current = new ConnectionProfile { Host = "rdp.example" };
        var updated = new ConnectionProfile { Host = "rdp.example" };

        switch (field)
        {
            case "audio": updated.Audio = !current.Audio; break;
            case "clipboard": updated.Clipboard = !current.Clipboard; break;
            case "udp": updated.Udp = !current.Udp; break;
            case "gfx": updated.Gfx = !current.Gfx; break;
            case "depth": updated.ColorDepth = 16; break;
            case "quality": updated.QualityProfile = "low"; break;
        }

        Assert.True(ConfigLoader.RequiresReconnect(current, updated));
    }
}
