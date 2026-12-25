using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImageConverter.Service;
using ImageConverter.Service.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace ImageConverter.Tests;

public class ConcurrencyTests
{
    [Fact]
    public async Task Avif_encode_returns_429_when_every_slot_is_taken()
    {
        await using var factory = WithConcurrency(avif: 1, batch: 2);
        var gate = factory.Services.GetRequiredService<HeavyWorkGate>();
        Assert.True(gate.TryEnterAvif());
        try
        {
            var client = factory.CreateClient();
            var busy = await ApiClient.ConvertAsync(
                client, SampleImages.Png(8, 6), "photo.png", "outputFormat=Avif&quality=80");

            Assert.Equal(HttpStatusCode.TooManyRequests, busy.StatusCode);
            Assert.Equal("2", busy.Headers.GetValues("Retry-After").Single());
            Assert.Equal(LocalImageConverterService.BusyMessage, await ErrorAsync(busy));

            var png = await ApiClient.ConvertAsync(
                client, SampleImages.Png(8, 6), "photo.png", "outputFormat=Png");
            Assert.Equal(HttpStatusCode.OK, png.StatusCode);
        }
        finally
        {
            gate.ExitAvif();
        }

        var recovered = await ApiClient.ConvertAsync(
            factory.CreateClient(), SampleImages.Png(8, 6), "photo.png", "outputFormat=Avif&quality=80");
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
    }

    [Fact]
    public async Task Batch_returns_429_when_every_batch_slot_is_taken()
    {
        await using var factory = WithConcurrency(avif: 2, batch: 1);
        var gate = factory.Services.GetRequiredService<HeavyWorkGate>();
        Assert.True(gate.TryEnterBatch());
        try
        {
            var client = factory.CreateClient();
            var busy = await ApiClient.ConvertBatchAsync(
                client,
                new[] { (SampleImages.Png(4, 4), "one.png") },
                "outputFormat=Png");

            Assert.Equal(HttpStatusCode.TooManyRequests, busy.StatusCode);
            Assert.Equal("2", busy.Headers.GetValues("Retry-After").Single());
            Assert.Equal(LocalImageConverterService.BusyMessage, await ErrorAsync(busy));

            var single = await ApiClient.ConvertAsync(
                client, SampleImages.Png(4, 4), "one.png", "outputFormat=Png");
            Assert.Equal(HttpStatusCode.OK, single.StatusCode);
        }
        finally
        {
            gate.ExitBatch();
        }
    }

    [Fact]
    public async Task Favicon_pack_is_not_blocked_by_the_avif_slot()
    {
        await using var factory = WithConcurrency(avif: 1, batch: 1);
        var gate = factory.Services.GetRequiredService<HeavyWorkGate>();
        Assert.True(gate.TryEnterAvif());
        try
        {
            var response = await ApiClient.ConvertAsync(
                factory.CreateClient(), SampleImages.Png(16, 16), "icon.png", "favicon=true");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            gate.ExitAvif();
        }
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("error").GetString() ?? "";
    }

    private static WebApplicationFactory<Program> WithConcurrency(int avif, int batch) =>
        new ApiFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:AvifConcurrency", avif.ToString());
            builder.UseSetting("RateLimiting:BatchConcurrency", batch.ToString());
            builder.UseSetting("RateLimiting:BusyRetryAfterSeconds", "2");
        });
}
