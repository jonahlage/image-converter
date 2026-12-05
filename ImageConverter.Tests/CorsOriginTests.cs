using ImageConverter.API;

namespace ImageConverter.Tests;

public class CorsOriginTests
{
    [Fact]
    public void Production_always_allows_github_pages_and_not_localhost()
    {
        var origins = StartupHelperExtension.ResolveAllowedOrigins(false, Array.Empty<string>(), null);

        Assert.Contains(StartupHelperExtension.GitHubPagesOrigin, origins);
        Assert.DoesNotContain("http://localhost:3000", origins);
        Assert.DoesNotContain("*", origins);
    }

    [Fact]
    public void Development_also_allows_the_local_frontend()
    {
        var origins = StartupHelperExtension.ResolveAllowedOrigins(true, Array.Empty<string>(), null);

        Assert.Contains("http://localhost:3000", origins);
        Assert.Contains("http://127.0.0.1:3000", origins);
        Assert.Contains(StartupHelperExtension.GitHubPagesOrigin, origins);
    }

    [Fact]
    public void Extra_origins_are_added_and_a_wildcard_is_ignored()
    {
        var origins = StartupHelperExtension.ResolveAllowedOrigins(
            false,
            new[] { "https://photos.example/" },
            "https://other.example, *, https://third.example");

        Assert.Contains(StartupHelperExtension.GitHubPagesOrigin, origins);
        Assert.Contains("https://photos.example", origins);
        Assert.Contains("https://other.example", origins);
        Assert.Contains("https://third.example", origins);
        Assert.DoesNotContain("*", origins);
        Assert.DoesNotContain("https://photos.example/", origins);
    }
}