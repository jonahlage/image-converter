using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImageConverter.API;
using Microsoft.AspNetCore.Hosting;

namespace ImageConverter.Tests;

public class HealthAndCorsTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public HealthAndCorsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Health_returns_200()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("healthy", body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Development_allows_localhost_and_pages_and_not_every_origin()
    {
        var client = _factory.CreateClient();

        Assert.Equal(
            StartupHelperExtension.GitHubPagesOrigin,
            await ApiClient.AllowOriginAsync(client, StartupHelperExtension.GitHubPagesOrigin));
        Assert.Equal(
            "http://localhost:3000",
            await ApiClient.AllowOriginAsync(client, "http://localhost:3000"));
        Assert.Null(await ApiClient.AllowOriginAsync(client, "https://evil.example"));
    }

    [Fact]
    public async Task Production_allows_github_pages_only_by_default()
    {
        await using var factory = new ApiFactory().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
        });
        var client = factory.CreateClient();

        Assert.Equal(
            StartupHelperExtension.GitHubPagesOrigin,
            await ApiClient.AllowOriginAsync(client, StartupHelperExtension.GitHubPagesOrigin));
        Assert.Null(await ApiClient.AllowOriginAsync(client, "http://localhost:3000"));
        Assert.Null(await ApiClient.AllowOriginAsync(client, "https://evil.example"));
    }
}
