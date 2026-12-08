using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RabbitRDP.Updates;

public sealed class GitHubReleaseClient : IReleaseClient
{
    private readonly HttpClient _httpClient;
    private readonly UpdateOptions _options;
    private readonly string _apiUrl;
    private readonly string _userAgent;

    public GitHubReleaseClient(HttpClient httpClient, UpdateOptions options)
    {
        _httpClient = httpClient;
        _options = options;
        _apiUrl = $"https://api.github.com/repos/{Uri.EscapeDataString(options.Owner)}/" +
                  $"{Uri.EscapeDataString(options.Repository)}/releases/latest";
        _userAgent = BuildUserAgent(options.CurrentVersion);
    }

    public static string BuildUserAgent(Version version) =>
        $"RabbitRDP/{version.Major}.{version.Minor}.{Math.Max(0, version.Build)} " +
        $"({Environment.OSVersion.Platform}; {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture})";

    public async Task<ReleaseCheckResult> GetLatestAsync(string? etag, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _apiUrl);
            request.Headers.UserAgent.ParseAdd(_userAgent);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            if (!string.IsNullOrWhiteSpace(etag))
                request.Headers.TryAddWithoutValidation("If-None-Match", etag);

            using var response = await _httpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            var responseETag = response.Headers.ETag?.Tag;
            if (response.StatusCode == HttpStatusCode.NotModified)
                return new ReleaseCheckResult(ReleaseCheckKind.NotModified, ETag: etag ?? responseETag);

            if (response.StatusCode == HttpStatusCode.NotFound)
                return new ReleaseCheckResult(ReleaseCheckKind.NoRelease, ETag: responseETag);

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return new ReleaseCheckResult(
                    ReleaseCheckKind.RateLimited,
                    ETag: responseETag,
                    Error: RateLimitMessage(response));
            }

            if (!response.IsSuccessStatusCode)
            {
                return new ReleaseCheckResult(
                    ReleaseCheckKind.Error,
                    ETag: responseETag,
                    Error: $"GitHub returned {(int)response.StatusCode} {response.ReasonPhrase}.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var dto = await JsonSerializer.DeserializeAsync<GitHubReleaseDto>(
                stream, GitHubJson.Options, cancellationToken);
            if (dto is null || string.IsNullOrWhiteSpace(dto.TagName))
                return new ReleaseCheckResult(ReleaseCheckKind.NoRelease, ETag: responseETag);

            if (!SemanticVersion.TryParse(dto.TagName, out var version))
            {
                return new ReleaseCheckResult(
                    ReleaseCheckKind.Error,
                    ETag: responseETag,
                    Error: $"Release tag '{dto.TagName}' is not a semantic version.");
            }

            if (dto.Draft || dto.Prerelease)
                return new ReleaseCheckResult(ReleaseCheckKind.NoRelease, ETag: responseETag);

            if (!Uri.TryCreate(dto.HtmlUrl, UriKind.Absolute, out var htmlUrl) ||
                htmlUrl.Scheme != Uri.UriSchemeHttps)
            {
                htmlUrl = new Uri($"https://github.com/{_options.Owner}/{_options.Repository}/releases");
            }

            var assets = new List<ReleaseAsset>();
            foreach (var asset in dto.Assets ?? [])
            {
                if (string.IsNullOrWhiteSpace(asset.Name) ||
                    !Uri.TryCreate(asset.BrowserDownloadUrl, UriKind.Absolute, out var downloadUrl) ||
                    downloadUrl.Scheme != Uri.UriSchemeHttps)
                {
                    continue;
                }

                assets.Add(new ReleaseAsset(
                    asset.Name,
                    downloadUrl,
                    asset.Size,
                    ParseSha256(asset.Digest)));
            }

            var versionText = dto.TagName.Trim().TrimStart('v', 'V');
            var release = new ReleaseInfo(version, versionText, dto.TagName, htmlUrl, assets);
            return new ReleaseCheckResult(ReleaseCheckKind.Found, release, responseETag);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new ReleaseCheckResult(ReleaseCheckKind.Error, Error: exception.Message);
        }
    }

    private static string? ParseSha256(string? digest)
    {
        const string prefix = "sha256:";
        if (string.IsNullOrWhiteSpace(digest) ||
            !digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var hash = digest[prefix.Length..].Trim();
        if (hash.Length != 64 || hash.Any(ch => !Uri.IsHexDigit(ch)))
            return null;
        return hash.ToLowerInvariant();
    }

    private static string RateLimitMessage(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var resetValues) &&
            long.TryParse(resetValues.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var reset))
        {
            var resetAt = DateTimeOffset.FromUnixTimeSeconds(reset);
            return $"GitHub rate limit reached until {resetAt:u}.";
        }

        return "GitHub rate limit reached.";
    }

    private sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; set; }

        [JsonPropertyName("assets")]
        public List<GitHubAssetDto>? Assets { get; set; }
    }

    private sealed class GitHubAssetDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("digest")]
        public string? Digest { get; set; }
    }

    private static class GitHubJson
    {
        public static readonly JsonSerializerOptions Options = new()
        {
            PropertyNameCaseInsensitive = true,
        };
    }
}
