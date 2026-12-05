using System.Net.Http.Json;
using Xunit;

namespace RabbitRDP.LicenseServer.Tests;

public sealed class LegacyEndpointsTests
{
    [Theory]
    [InlineData("POST", "/v1/trial")]
    [InlineData("POST", "/v1/activate")]
    [InlineData("POST", "/v1/refresh")]
    [InlineData("POST", "/v1/deactivate")]
    [InlineData("GET", "/v1/revocations?since=0")]
    public async Task Removed_endpoints_return_404(string method, string path)
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
            request.Content = JsonContent.Create(new { key = "x", hwid = "y" });

        using var response = await client.SendAsync(request);

        Assert.Equal(404, (int)response.StatusCode);
    }

    [Fact]
    public async Task Health_reports_the_signing_key()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health");
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();

        Assert.Equal(200, (int)response.StatusCode);
        Assert.NotNull(body);
        Assert.Equal("ok", body!["status"].ToString());
        Assert.Equal("test", body["kid"].ToString());
        Assert.Equal("https://lic.rabbitrdp.ru", body["publicBaseUrl"].ToString());
        Assert.False(string.IsNullOrWhiteSpace(body["publicKey"].ToString()));
    }
}
