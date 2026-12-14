using RabbitRDP;

namespace RabbitRDP.Core.Tests;

public sealed class AutoReconnectTests
{
    [Fact]
    public void PolicyRequiresPaidEnabledConnectedAndUnexpectedReason()
    {
        Assert.True(AutoReconnectPolicy.CanStart(
            isPaid: true, settingEnabled: true, wasConnected: true,
            DisconnectReasonKind.ConnectionLost));
        Assert.True(AutoReconnectPolicy.CanStart(
            isPaid: true, settingEnabled: true, wasConnected: true,
            DisconnectReasonKind.SessionEnded));

        Assert.False(AutoReconnectPolicy.CanStart(
            isPaid: false, settingEnabled: true, wasConnected: true,
            DisconnectReasonKind.ConnectionLost));
        Assert.False(AutoReconnectPolicy.CanStart(
            isPaid: true, settingEnabled: false, wasConnected: true,
            DisconnectReasonKind.ConnectionLost));
        Assert.False(AutoReconnectPolicy.CanStart(
            isPaid: true, settingEnabled: true, wasConnected: false,
            DisconnectReasonKind.ConnectionLost));

        foreach (var terminal in new[]
                 {
                     DisconnectReasonKind.AnotherUser,
                     DisconnectReasonKind.IdleTimeout,
                     DisconnectReasonKind.Logoff,
                     DisconnectReasonKind.ServerError,
                     DisconnectReasonKind.AccessDenied,
                     DisconnectReasonKind.ConnectFailed,
                 })
        {
            Assert.False(AutoReconnectPolicy.CanStart(
                isPaid: true, settingEnabled: true, wasConnected: true, terminal));
        }
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(-10, 5)]
    [InlineData(4, 5)]
    [InlineData(5, 5)]
    [InlineData(30, 30)]
    [InlineData(300, 300)]
    [InlineData(301, 300)]
    public void NormalizeSecondsClampsToSupportedRange(int input, int expected) =>
        Assert.Equal(expected, AutoReconnectPolicy.NormalizeSeconds(input));

    [Theory]
    [InlineData(3, "access denied", true, DisconnectReasonKind.AccessDenied)]
    [InlineData(3, "Connection denied due to privileges", true, DisconnectReasonKind.AccessDenied)]
    [InlineData(3, "another user connected", true, DisconnectReasonKind.AnotherUser)]
    [InlineData(0, "The session was taken over by other connection", true, DisconnectReasonKind.AnotherUser)]
    [InlineData(0, "idle timeout", true, DisconnectReasonKind.IdleTimeout)]
    [InlineData(0, "user logoff", true, DisconnectReasonKind.Logoff)]
    [InlineData(3, "server not ready", true, DisconnectReasonKind.ServerError)]
    [InlineData(3, "connection ended", true, DisconnectReasonKind.ConnectionLost)]
    [InlineData(3, "", true, DisconnectReasonKind.ConnectionLost)]
    [InlineData(0, "", true, DisconnectReasonKind.SessionEnded)]
    [InlineData(3, "connection ended", false, DisconnectReasonKind.ConnectFailed)]
    [InlineData(3, "denied", false, DisconnectReasonKind.AccessDenied)]
    public void ClassifierMatchesReasons(int state, string info, bool wasConnected,
                                         DisconnectReasonKind expected) =>
        Assert.Equal(expected, DisconnectReasonClassifier.Classify(state, info, wasConnected));

    [Fact]
    public void ConfigDefaultsAndClampsAutoReconnect()
    {
        var root = new AppConfig();
        Assert.True(root.AutoReconnect);
        Assert.Equal(30, root.AutoReconnectSeconds);

        var path = Path.Combine(Path.GetTempPath(), $"rabbitrdp-autoreconnect-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path,
                """
                {
                  "autoReconnectSeconds": 999,
                  "connections": []
                }
                """);
            var (loaded, _, _) = ConfigLoader.Load(path);
            Assert.True(loaded.AutoReconnect);
            Assert.Equal(300, loaded.AutoReconnectSeconds);

            loaded.AutoReconnect = false;
            loaded.AutoReconnectSeconds = 2;
            ConfigLoader.Save(path, loaded);

            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            Assert.False(document.RootElement.GetProperty("autoReconnect").GetBoolean());
            Assert.Equal(5, document.RootElement.GetProperty("autoReconnectSeconds").GetInt32());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
