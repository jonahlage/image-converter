using Microsoft.AspNetCore.Mvc.Testing;

namespace ImageConverter.Tests;

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        // Existing conversion tests share one host per class and must not trip
        // the production per-IP window. Rate-limit tests override these values.
        builder.UseSetting("RateLimiting:PermitLimit", "10000");
        builder.UseSetting("RateLimiting:AvifConcurrency", "32");
        builder.UseSetting("RateLimiting:BatchConcurrency", "32");
    }
}
