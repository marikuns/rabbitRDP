using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace RabbitRDP.Updates.Tests;

public sealed class UpdateServiceTests
{
    private static readonly Uri AssetUri =
        new("https://github.com/marikuns/rabbitRDP/releases/download/v0.27.0/RabbitRDP-0.27.0-win-x64.zip");

    [Fact]
    public async Task NewerReleaseBecomesAvailable()
    {
        using var fixture = new Fixture();
        fixture.ReleaseClient.Result = Found(ReleaseWithWindowsAsset("abc"));

        var snapshot = await fixture.Service.CheckAsync();

        Assert.Equal(UpdatePhase.Available, snapshot.Phase);
        Assert.Equal("0.27.0", snapshot.Version);
        Assert.True(snapshot.ShowsBadge);
    }

    [Fact]
    public async Task SameVersionIsUpToDate()
    {
        using var fixture = new Fixture(current: new Version(0, 27, 0));
        fixture.ReleaseClient.Result = Found(ReleaseWithWindowsAsset("abc"));

        var snapshot = await fixture.Service.CheckAsync();

        Assert.Equal(UpdatePhase.UpToDate, snapshot.Phase);
        Assert.False(snapshot.ShowsBadge);
    }

    [Fact]
    public async Task MissingPlatformAssetDoesNotOfferUpdate()
    {
        using var fixture = new Fixture();
        var release = new ReleaseInfo(
            SemanticVersion.Parse("0.27.0"),
            "0.27.0",
            "v0.27.0",
            new Uri("https://github.com/marikuns/rabbitRDP/releases/tag/v0.27.0"),
            new[]
            {
                new ReleaseAsset("RabbitRDP-0.27.0-linux-x64.tar.gz",
                    new Uri("https://github.com/marikuns/rabbitRDP/releases/download/v0.27.0/RabbitRDP-0.27.0-linux-x64.tar.gz"),
                    100, "abc"),
            });
        fixture.ReleaseClient.Result = Found(release);

        var snapshot = await fixture.Service.CheckAsync();

        Assert.Equal(UpdatePhase.UpToDate, snapshot.Phase);
        Assert.False(snapshot.ShowsBadge);
    }

    [Fact]
    public async Task DownloadVerifiesDigestAndStagesPackage()
    {
        using var fixture = new Fixture();
        var zip = CreateZip(("RabbitRDP.exe", "fake exe"), ("config.example.json", "{}"));
        var digest = Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant();
        fixture.ReleaseClient.Result = Found(ReleaseWithWindowsAsset(digest));
        fixture.DownloadHandler.Content = zip;

        await fixture.Service.CheckAsync();
        var ok = await fixture.Service.DownloadAsync();

        Assert.True(ok);
        Assert.Equal(UpdatePhase.Ready, fixture.Service.Snapshot.Phase);
        var ready = fixture.Service.CurrentReadyPackage;
        Assert.NotNull(ready);
        Assert.True(Directory.Exists(ready!.SourcePath));
        Assert.True(File.Exists(Path.Combine(ready.SourcePath, "RabbitRDP.exe")));
        Assert.Equal(digest, ready.Sha256);
    }

    [Fact]
    public async Task DigestMismatchFailsWithoutReadyPackage()
    {
        using var fixture = new Fixture();
        var zip = CreateZip(("RabbitRDP.exe", "fake exe"));
        fixture.ReleaseClient.Result = Found(ReleaseWithWindowsAsset(new string('0', 64)));
        fixture.DownloadHandler.Content = zip;

        await fixture.Service.CheckAsync();
        var ok = await fixture.Service.DownloadAsync();

        Assert.False(ok);
        Assert.Equal(UpdatePhase.Failed, fixture.Service.Snapshot.Phase);
        Assert.Null(fixture.Service.CurrentReadyPackage);
    }

    [Fact]
    public async Task ReadyPackageSurvivesServiceRestart()
    {
        using var fixture = new Fixture();
        var zip = CreateZip(("RabbitRDP.exe", "fake exe"));
        var digest = Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant();
        fixture.ReleaseClient.Result = Found(ReleaseWithWindowsAsset(digest));
        fixture.DownloadHandler.Content = zip;

        await fixture.Service.CheckAsync();
        await fixture.Service.DownloadAsync();
        var readyPath = fixture.Service.CurrentReadyPackage!.SourcePath;

        using var restarted = new Fixture(directory: fixture.Directory);
        Assert.Equal(UpdatePhase.Ready, restarted.Service.Snapshot.Phase);
        Assert.NotNull(restarted.Service.CurrentReadyPackage);
        Assert.Equal(readyPath, restarted.Service.CurrentReadyPackage!.SourcePath);
    }

    [Fact]
    public async Task ClearReadyRemovesStaging()
    {
        using var fixture = new Fixture();
        var zip = CreateZip(("RabbitRDP.exe", "fake exe"));
        var digest = Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant();
        fixture.ReleaseClient.Result = Found(ReleaseWithWindowsAsset(digest));
        fixture.DownloadHandler.Content = zip;

        await fixture.Service.CheckAsync();
        await fixture.Service.DownloadAsync();
        var readyPath = fixture.Service.CurrentReadyPackage!.SourcePath;

        fixture.Service.ClearReady();

        Assert.Null(fixture.Service.CurrentReadyPackage);
        Assert.False(Directory.Exists(readyPath));
        Assert.Equal(UpdatePhase.Idle, fixture.Service.Snapshot.Phase);
    }

    [Fact]
    public async Task CheckDoesNotOfferOlderReleaseThanReadyPackage()
    {
        using var fixture = new Fixture();
        var zip = CreateZip(("RabbitRDP.exe", "fake exe"));
        var digest = Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant();
        fixture.ReleaseClient.Result = Found(ReleaseWithWindowsAsset(digest));
        fixture.DownloadHandler.Content = zip;

        await fixture.Service.CheckAsync();
        var downloaded = await fixture.Service.DownloadAsync();
        Assert.True(downloaded);
        Assert.Equal(UpdatePhase.Ready, fixture.Service.Snapshot.Phase);
        Assert.NotNull(fixture.Service.CurrentReadyPackage);
        fixture.ReleaseClient.Result = Found(ReleaseWithWindowsAsset(digest));

        var snapshot = await fixture.Service.CheckAsync();

        Assert.Equal(UpdatePhase.Ready, snapshot.Phase);
        Assert.Equal("0.27.0", snapshot.Version);
    }

    [Fact]
    public async Task FirstCheckAfterRestartRequestsFullRelease()
    {
        using var fixture = new Fixture();
        fixture.ReleaseClient.Result = Found(ReleaseWithWindowsAsset(new string('a', 64)));
        await fixture.Service.CheckAsync();

        using var restarted = new Fixture(directory: fixture.Directory);
        restarted.ReleaseClient.Result = Found(ReleaseWithWindowsAsset(new string('a', 64)));
        await restarted.Service.CheckAsync();

        Assert.Null(restarted.ReleaseClient.LastETag);
    }

    [Fact]
    public async Task NotModifiedKeepsUpToDateWithoutBadge()
    {
        using var fixture = new Fixture();
        fixture.ReleaseClient.Result = new ReleaseCheckResult(
            ReleaseCheckKind.NotModified, ETag: "\"etag\"");

        var snapshot = await fixture.Service.CheckAsync();

        Assert.Equal(UpdatePhase.UpToDate, snapshot.Phase);
        Assert.False(snapshot.ShowsBadge);
    }

    [Fact]
    public async Task NotModifiedKeepsAvailableBadgeWithinSession()
    {
        using var fixture = new Fixture();
        fixture.ReleaseClient.Result = Found(ReleaseWithWindowsAsset(new string('a', 64)));

        await fixture.Service.CheckAsync();
        fixture.ReleaseClient.Result = new ReleaseCheckResult(
            ReleaseCheckKind.NotModified, ETag: "\"etag\"");
        var snapshot = await fixture.Service.CheckAsync();

        Assert.Equal(UpdatePhase.Available, snapshot.Phase);
        Assert.Equal("0.27.0", snapshot.Version);
    }

    [Fact]
    public async Task MissingDigestDoesNotOfferUpdate()
    {
        using var fixture = new Fixture();
        var release = new ReleaseInfo(
            SemanticVersion.Parse("0.27.0"),
            "0.27.0",
            "v0.27.0",
            new Uri("https://github.com/marikuns/rabbitRDP/releases/tag/v0.27.0"),
            new[] { new ReleaseAsset("RabbitRDP-0.27.0-win-x64.zip", AssetUri, 100, null) });
        fixture.ReleaseClient.Result = Found(release);

        var snapshot = await fixture.Service.CheckAsync();

        Assert.Equal(UpdatePhase.UpToDate, snapshot.Phase);
        Assert.False(snapshot.ShowsBadge);
    }

    private static ReleaseCheckResult Found(ReleaseInfo release) =>
        new(ReleaseCheckKind.Found, release, "\"etag\"");

    private static ReleaseInfo ReleaseWithWindowsAsset(string digest) =>
        new(
            SemanticVersion.Parse("0.27.0"),
            "0.27.0",
            "v0.27.0",
            new Uri("https://github.com/marikuns/rabbitRDP/releases/tag/v0.27.0"),
            new[] { new ReleaseAsset("RabbitRDP-0.27.0-win-x64.zip", AssetUri, 100, digest) });

    private static byte[] CreateZip(params (string Name, string Content)[] entries)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var stream = entry.Open();
                using var writer = new StreamWriter(stream, Encoding.UTF8);
                writer.Write(content);
            }
        }
        return memory.ToArray();
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture(Version? current = null, string? directory = null)
        {
            Directory = directory ?? TestWorkspace.CreateTempDirectory();
            ReleaseClient = new FakeReleaseClient();
            DownloadHandler = new DownloadStub();
            var options = new UpdateOptions
            {
                CurrentVersion = current ?? new Version(0, 26, 0),
                Platform = UpdatePlatform.WindowsX64,
                DataDirectory = Directory,
                Log = _ => { },
            };
            var store = new UpdateStateStore(Directory);
            Service = new UpdateService(
                options, ReleaseClient, store, new HttpClient(DownloadHandler));
        }

        public string Directory { get; }
        public FakeReleaseClient ReleaseClient { get; }
        public DownloadStub DownloadHandler { get; }
        public UpdateService Service { get; }

        public void Dispose()
        {
            TestWorkspace.Delete(Directory);
        }
    }

    private sealed class DownloadStub : HttpMessageHandler
    {
        public byte[] Content { get; set; } = Array.Empty<byte>();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Content),
            };
            return Task.FromResult(response);
        }
    }
}
