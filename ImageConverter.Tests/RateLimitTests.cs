using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImageConverter.API;
using ImageConverter.Service;
using ImageConverter.Service.Services;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ImageConverter.Tests;

public class RateLimitTests
{
    [Fact]
    public async Task Convert_returns_429_and_retry_after_when_the_ip_exceeds_the_limit()
    {
        await using var factory = WithRateLimits(permitLimit: 2);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.10");

        Assert.Equal(HttpStatusCode.OK, (await ConvertAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ConvertAsync(client)).StatusCode);

        var limited = await ConvertAsync(client);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.TryGetValues("Retry-After", out var retry));
        Assert.True(int.Parse(retry!.Single()) >= 1);
        Assert.Equal(LocalImageConverterService.RateLimitedMessage, await ErrorAsync(limited));
    }

    [Fact]
    public async Task Rate_limits_are_isolated_per_forwarded_client_ip()
    {
        await using var factory = WithRateLimits(permitLimit: 1);
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await ConvertAsync(client, "203.0.113.20")).StatusCode);
        var firstLimited = await ConvertAsync(client, "203.0.113.20");
        Assert.Equal(HttpStatusCode.TooManyRequests, firstLimited.StatusCode);

        var otherIp = await ConvertAsync(client, "203.0.113.21");
        Assert.Equal(HttpStatusCode.OK, otherIp.StatusCode);
    }

    [Fact]
    public async Task Health_is_exempt_from_the_convert_rate_limit()
    {
        await using var factory = WithRateLimits(permitLimit: 1);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.30");

        Assert.Equal(HttpStatusCode.OK, (await ConvertAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await ConvertAsync(client)).StatusCode);

        for (var i = 0; i < 5; i++)
        {
            var health = await client.GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        }
    }

    [Fact]
    public async Task Throttled_responses_keep_cors_headers_for_github_pages()
    {
        await using var factory = WithRateLimits(permitLimit: 1);
        var client = factory.CreateClient();

        using var first = ConvertRequest("203.0.113.40");
        first.Headers.TryAddWithoutValidation("Origin", StartupHelperExtension.GitHubPagesOrigin);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(first)).StatusCode);

        using var second = ConvertRequest("203.0.113.40");
        second.Headers.TryAddWithoutValidation("Origin", StartupHelperExtension.GitHubPagesOrigin);
        var limited = await client.SendAsync(second);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(
            StartupHelperExtension.GitHubPagesOrigin,
            limited.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains(
            "Retry-After",
            limited.Headers.GetValues("Access-Control-Expose-Headers").Single(),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Batch_endpoint_uses_the_same_per_ip_limit()
    {
        await using var factory = WithRateLimits(permitLimit: 1);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.50");

        var first = await ApiClient.ConvertBatchAsync(
            client, new[] { (SampleImages.Png(4, 4), "one.png") }, "outputFormat=Png");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var limited = await ApiClient.ConvertBatchAsync(
            client, new[] { (SampleImages.Png(4, 4), "two.png") }, "outputFormat=Png");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(LocalImageConverterService.RateLimitedMessage, await ErrorAsync(limited));
    }

    [Fact]
    public async Task Missing_forwarded_header_falls_back_to_the_connection_address()
    {
        await using var factory = WithRateLimits(permitLimit: 1);
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await ConvertAsync(client)).StatusCode);
        var limited = await ConvertAsync(client);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(LocalImageConverterService.RateLimitedMessage, await ErrorAsync(limited));
    }

    [Fact]
    public void Client_ip_falls_back_when_the_connection_address_is_missing()
    {
        Assert.Equal(ClientIp.Unknown, ClientIp.Resolve((System.Net.IPAddress?)null));
        Assert.Equal("203.0.113.9", ClientIp.Resolve(System.Net.IPAddress.Parse("203.0.113.9")));
        Assert.Equal(
            "203.0.113.9",
            ClientIp.Resolve(System.Net.IPAddress.Parse("::ffff:203.0.113.9")));
    }

    private static Task<HttpResponseMessage> ConvertAsync(HttpClient client, string? forwardedFor = null)
    {
        if (forwardedFor is null)
            return ApiClient.ConvertAsync(client, SampleImages.Png(4, 4), "photo.png", "outputFormat=Png");

        return SendConvertAsync(client, forwardedFor);
    }

    private static async Task<HttpResponseMessage> SendConvertAsync(HttpClient client, string forwardedFor)
    {
        using var request = ConvertRequest(forwardedFor);
        return await client.SendAsync(request);
    }

    private static HttpRequestMessage ConvertRequest(string forwardedFor)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(SampleImages.Png(4, 4));
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        content.Add(file, "file", "photo.png");
        var request = new HttpRequestMessage(HttpMethod.Post, "/image-converter/local/convert?outputFormat=Png")
        {
            Content = content
        };
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", forwardedFor);
        return request;
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("error").GetString() ?? "";
    }

    private static WebApplicationFactory<Program> WithRateLimits(int permitLimit) =>
        new ApiFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:PermitLimit", permitLimit.ToString());
            builder.UseSetting("RateLimiting:WindowSeconds", "60");
            builder.UseSetting("RateLimiting:QueueLimit", "0");
        });
}
