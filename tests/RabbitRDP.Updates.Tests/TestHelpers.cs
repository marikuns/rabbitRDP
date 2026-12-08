using System.Net;
using System.Text;

namespace RabbitRDP.Updates.Tests;

internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

    public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        _responder = responder;
    }

    public List<HttpRequestMessage> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(_responder(request));
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/vnd.github+json"),
        };
        response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"release-etag\"");
        return response;
    }
}

internal static class TestWorkspace
{
    public static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "rabbitrdp-update-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public static void Delete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best effort cleanup.
        }
    }
}

internal sealed class FakeReleaseClient : IReleaseClient
{
    public ReleaseCheckResult Result { get; set; } =
        new(ReleaseCheckKind.NoRelease);

    public string? LastETag { get; private set; }

    public Task<ReleaseCheckResult> GetLatestAsync(string? etag, CancellationToken cancellationToken)
    {
        LastETag = etag;
        return Task.FromResult(Result);
    }
}
