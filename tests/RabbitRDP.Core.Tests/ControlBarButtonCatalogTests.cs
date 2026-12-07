using RabbitRDP;

namespace RabbitRDP.Core.Tests;

public sealed class ControlBarButtonCatalogTests
{
    [Fact]
    public void NormalizeAddsConnectionInfoToOldSettings()
    {
        var settings = ControlBarButtonCatalog.Normalize(
        [
            new ControlBarButtonState(ControlBarButtonCatalog.Connections),
        ]);

        var info = settings.Single(s => s.Id == ControlBarButtonCatalog.ConnectionInfo);
        Assert.True(info.Visible);
    }

    [Fact]
    public void NormalizeAddsPanelAlwaysVisibleToOldSettings()
    {
        var settings = ControlBarButtonCatalog.Normalize(
        [
            new ControlBarButtonState(ControlBarButtonCatalog.Connections),
        ]);

        var toggle = settings.Single(s => s.Id == ControlBarButtonCatalog.PanelAlwaysVisible);
        Assert.True(toggle.Visible);
    }

    [Fact]
    public void ConnectionInfoCanBeHidden()
    {
        var settings = ControlBarButtonCatalog.Normalize(
        [
            new ControlBarButtonState(ControlBarButtonCatalog.ConnectionInfo, visible: false),
        ]);

        var info = settings.Single(s => s.Id == ControlBarButtonCatalog.ConnectionInfo);
        Assert.False(info.Visible);
    }
}
