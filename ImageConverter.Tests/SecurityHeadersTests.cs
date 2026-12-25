using System.Net;
using ImageConverter.API;

namespace ImageConverter.Tests;

public class SecurityHeadersTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;

    public SecurityHeadersTests(ApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Health_returns_the_security_headers()
    {
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertSecurityHeaders(response);
    }

    [Fact]
    public async Task Conversion_returns_the_security_headers()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(8, 6), "photo.png", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        AssertSecurityHeaders(response);
    }

    [Fact]
    public async Task Batch_zip_returns_the_security_headers()
    {
        var response = await ApiClient.ConvertBatchAsync(
            _client,
            new[] { (SampleImages.Png(6, 4), "one.png"), (SampleImages.Png(4, 6), "two.png") },
            "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(BatchZipResult.ContentTypeValue, response.Content.Headers.ContentType?.MediaType);
        AssertSecurityHeaders(response);
    }

    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        Assert.Equal(SecurityHeaders.ContentTypeOptions, Header(response, "X-Content-Type-Options"));
        Assert.Equal(SecurityHeaders.ReferrerPolicy, Header(response, "Referrer-Policy"));
        Assert.Equal(SecurityHeaders.FrameOptions, Header(response, "X-Frame-Options"));
        Assert.Equal(SecurityHeaders.PermissionsPolicy, Header(response, "Permissions-Policy"));
    }

    private static string Header(HttpResponseMessage response, string name)
    {
        Assert.True(response.Headers.TryGetValues(name, out var values), name);
        return values!.Single();
    }
}
