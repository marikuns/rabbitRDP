using System.Net;

namespace RabbitRDP.Updates.Tests;

public sealed class GitHubReleaseClientTests
{
    private static UpdateOptions Options => new()
    {
        CurrentVersion = new Version(0, 26, 0),
        Platform = UpdatePlatform.WindowsX64,
    };

    private const string ReleaseJson = """
{
  "tag_name": "v0.27.0",
  "html_url": "https://github.com/marikuns/rabbitRDP/releases/tag/v0.27.0",
  "draft": false,
  "prerelease": false,
  "assets": [
    {
      "name": "RabbitRDP-0.27.0-win-x64.zip",
      "browser_download_url": "https://github.com/marikuns/rabbitRDP/releases/download/v0.27.0/RabbitRDP-0.27.0-win-x64.zip",
      "size": 123456,
      "digest": "sha256:892f5b86cacd2cd5824eaa3a6358d307b6e88a15825f19cd19fdfd65c3fc0b03"
    },
    {
      "name": "RabbitRDP-0.27.0-linux-x64.tar.gz",
      "browser_download_url": "https://github.com/marikuns/rabbitRDP/releases/download/v0.27.0/RabbitRDP-0.27.0-linux-x64.tar.gz",
      "size": 654321,
      "digest": "sha256:9db72cca4d55aa9a55755eee9691da1381278b4baf61355dfb8ddebb53e1d19f"
    }
  ]
}
""";

    [Fact]
    public async Task ParsesLatestReleaseAndDigest()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(ReleaseJson));
        var client = new GitHubReleaseClient(new HttpClient(handler), Options);

        var result = await client.GetLatestAsync(null, CancellationToken.None);

        Assert.Equal(ReleaseCheckKind.Found, result.Kind);
        Assert.NotNull(result.Release);
        Assert.Equal("0.27.0", result.Release!.VersionText);
        Assert.Equal(2, result.Release.Assets.Count);
        Assert.Equal(
            "892f5b86cacd2cd5824eaa3a6358d307b6e88a15825f19cd19fdfd65c3fc0b03",
            result.Release.Assets[0].Sha256);
        Assert.Equal("\"release-etag\"", result.ETag);
        Assert.Contains(
            "RabbitRDP/0.26.0",
            handler.Requests[0].Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task SendsIfNoneMatch()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(
            "", HttpStatusCode.NotModified));
        var client = new GitHubReleaseClient(new HttpClient(handler), Options);

        var result = await client.GetLatestAsync("\"cached\"", CancellationToken.None);

        Assert.Equal(ReleaseCheckKind.NotModified, result.Kind);
        Assert.Contains(
            "\"cached\"",
            handler.Requests[0].Headers.IfNoneMatch.Select(tag => tag.Tag));
    }

    [Fact]
    public async Task HandlesRateLimit()
    {
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.Add("X-RateLimit-Reset", "1767225600");
            return response;
        });
        var client = new GitHubReleaseClient(new HttpClient(handler), Options);

        var result = await client.GetLatestAsync(null, CancellationToken.None);

        Assert.Equal(ReleaseCheckKind.RateLimited, result.Kind);
        Assert.Contains("rate limit", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task HandlesMissingRelease()
    {
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.NotFound));
        var client = new GitHubReleaseClient(new HttpClient(handler), Options);

        var result = await client.GetLatestAsync(null, CancellationToken.None);

        Assert.Equal(ReleaseCheckKind.NoRelease, result.Kind);
    }

    [Fact]
    public async Task RejectsNonSemanticTag()
    {
        const string json = """
{
  "tag_name": "nightly",
  "html_url": "https://github.com/marikuns/rabbitRDP/releases/tag/nightly",
  "assets": []
}
""";
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(json));
        var client = new GitHubReleaseClient(new HttpClient(handler), Options);

        var result = await client.GetLatestAsync(null, CancellationToken.None);

        Assert.Equal(ReleaseCheckKind.Error, result.Kind);
        Assert.Contains("semantic version", result.Error);
    }

    [Fact]
    public async Task IgnoresPrereleaseAndDraft()
    {
        const string json = """
{
  "tag_name": "v0.28.0",
  "html_url": "https://github.com/marikuns/rabbitRDP/releases/tag/v0.28.0",
  "draft": false,
  "prerelease": true,
  "assets": []
}
""";
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(json));
        var client = new GitHubReleaseClient(new HttpClient(handler), Options);

        var result = await client.GetLatestAsync(null, CancellationToken.None);

        Assert.Equal(ReleaseCheckKind.NoRelease, result.Kind);
    }
}
