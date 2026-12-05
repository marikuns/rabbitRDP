using System.Text.Json;
using RabbitRDP;

namespace RabbitRDP.Core.Tests;

public sealed class ConfigTests
{
    [Fact]
    public void LoadSavePreservesUnknownRootAndProfileFields()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rabbitrdp-core-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path,
                """
                {
                  "lastConnection": "office",
                  "futureRoot": { "enabled": true },
                  "connections": [
                    { "id": "a", "name": "office", "host": "rdp.example", "futureProfile": 42 }
                  ]
                }
                """);

            var (root, selected, monitors) = ConfigLoader.Load(path);
            Assert.Single(root.Connections);
            Assert.Equal("a", selected?.Id);
            Assert.Single(monitors);

            ConfigLoader.Save(path, root);

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            Assert.True(document.RootElement.TryGetProperty("futureRoot", out var futureRoot));
            Assert.True(futureRoot.GetProperty("enabled").GetBoolean());
            var profile = document.RootElement.GetProperty("connections")[0];
            Assert.True(profile.TryGetProperty("futureProfile", out var futureProfile));
            Assert.Equal(42, futureProfile.GetInt32());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AutoLayoutUsesProvidedLocalMonitors()
    {
        var monitors = new List<MonitorLayout>
        {
            new(1920, 0, 1280, 720),
            new(0, 0, 1920, 1080, primary: true),
        };
        var profile = new ConnectionProfile { MonitorsMode = "auto" };

        var layout = ConfigLoader.ResolveLayout(profile, monitors);

        Assert.Equal(2, layout.Count);
        Assert.Equal(0, layout.Min(m => m.X));
        Assert.Equal(0, layout.Min(m => m.Y));
    }

    [Fact]
    public void AutoLayoutFallsBackToDefault()
    {
        var layout = ConfigLoader.ResolveLayout(null, null);
        var monitor = Assert.Single(layout);
        Assert.Equal(1280, monitor.Width);
        Assert.Equal(720, monitor.Height);
        Assert.True(monitor.Primary);
    }
}
