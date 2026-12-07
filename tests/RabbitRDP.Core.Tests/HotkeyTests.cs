using RabbitRDP;

namespace RabbitRDP.Core.Tests;

public sealed class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+F10", true, false, false, false, 0x79)]
    [InlineData("Ctrl+Shift+F12", true, false, true, false, 0x7B)]
    [InlineData("Shift+F9", false, false, true, false, 0x78)]
    [InlineData("Alt+M", false, true, false, false, 0x4D)]
    [InlineData("Ctrl+Home", true, false, false, false, 0x24)]
    [InlineData("Alt+;", false, true, false, false, 0xBA)]
    [InlineData("Ctrl+NumPad5", true, false, false, false, 0x65)]
    public void ParsesSupportedGestures(
        string text, bool ctrl, bool alt, bool shift, bool win, int virtualKey)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(new HotkeyGesture(ctrl, alt, shift, win, virtualKey), gesture);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("M")]
    [InlineData("F9")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Ctrl+Unknown")]
    public void RejectsUnsupportedGestures(string text) =>
        Assert.False(HotkeyGesture.TryParse(text, out _));

    [Fact]
    public void FormatsCanonicalOrder()
    {
        Assert.True(HotkeyGesture.TryParse("Shift+Ctrl+F12", out var gesture));
        Assert.Equal("Ctrl+Shift+F12", gesture.Format());
    }

    [Fact]
    public void NormalizeFillsDefaultsForOldConfig()
    {
        var settings = HotkeyCatalog.Normalize(null);

        Assert.Equal(4, settings.Count);
        Assert.Equal("Ctrl+F10", settings[HotkeyCatalog.ToggleControlBar]);
        Assert.Equal("Ctrl+F11", settings[HotkeyCatalog.ToggleFullscreen]);
        Assert.Equal("Ctrl+F12", settings[HotkeyCatalog.MinimizeWindow]);
        Assert.Equal("Ctrl+Shift+F12", settings[HotkeyCatalog.ToggleDebugPreview]);
    }

    [Fact]
    public void NormalizeDropsUnknownAndRepairsInvalid()
    {
        var settings = HotkeyCatalog.Normalize(new Dictionary<string, string>
        {
            ["unknownAction"] = "Ctrl+F5",
            [HotkeyCatalog.ToggleControlBar] = "M",
            [HotkeyCatalog.MinimizeWindow] = "Alt+M",
        });

        Assert.False(settings.ContainsKey("unknownAction"));
        Assert.Equal("Ctrl+F10", settings[HotkeyCatalog.ToggleControlBar]);
        Assert.Equal("Alt+M", settings[HotkeyCatalog.MinimizeWindow]);
    }

    [Fact]
    public void NormalizeResolvesDuplicateWithDefault()
    {
        var settings = HotkeyCatalog.Normalize(new Dictionary<string, string>
        {
            [HotkeyCatalog.ToggleFullscreen] = "Ctrl+F10",
        });

        Assert.Equal("Ctrl+F10", settings[HotkeyCatalog.ToggleControlBar]);
        Assert.Equal("Ctrl+F11", settings[HotkeyCatalog.ToggleFullscreen]);
    }

    [Fact]
    public void MapMatchesModifiersExactly()
    {
        var map = HotkeyMap.FromDictionary(new Dictionary<string, string>
        {
            [HotkeyCatalog.MinimizeWindow] = "Ctrl+F12",
        });

        Assert.Equal(HotkeyCatalog.MinimizeWindow,
            map.Match(0x7B, ctrl: true, alt: false, shift: false, win: false));
        Assert.Null(map.Match(0x7B, ctrl: true, alt: true, shift: false, win: false));
        Assert.Null(map.Match(0x7B, ctrl: false, alt: false, shift: false, win: false));
    }
}
