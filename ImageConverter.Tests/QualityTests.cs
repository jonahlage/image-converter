using System.Globalization;
using System.Net;
using ImageConverter.Service;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace ImageConverter.Tests;

public class QualityTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;

    public QualityTests(ApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Theory]
    [InlineData("Jpeg")]
    [InlineData("Webp")]
    public async Task Lower_quality_produces_a_smaller_file(string format)
    {
        var source = SampleImages.NoisyPng(64, 64);
        var small = await ConvertAsync(source, $"outputFormat={format}&quality=10");
        var large = await ConvertAsync(source, $"outputFormat={format}&quality=95");

        Assert.True(small.Length < large.Length, $"{format} q=10 was {small.Length} bytes, q=95 was {large.Length}.");
    }

    [Fact]
    public async Task Omitted_quality_keeps_the_historical_jpeg_default()
    {
        var source = SampleImages.NoisyPng(32, 32);
        var omitted = await ConvertAsync(source, "outputFormat=Jpeg");
        var explicitDefault = await ConvertAsync(source, "outputFormat=Jpeg&jpegQuality=90");
        var overridden = await ConvertAsync(source, "outputFormat=Jpeg&jpegQuality=90&quality=40");
        var qualityOnly = await ConvertAsync(source, "outputFormat=Jpeg&quality=90");

        Assert.Equal(explicitDefault, omitted);
        Assert.Equal(explicitDefault, qualityOnly);
        Assert.True(overridden.Length < explicitDefault.Length);
    }

    [Fact]
    public async Task Omitted_quality_and_lossless_keep_the_previous_webp_encoder()
    {
        var source = SampleImages.NoisyPng(32, 32);
        var omitted = await ConvertAsync(source, "outputFormat=Webp");
        var explicitDefaults = await ConvertAsync(source, "outputFormat=Webp&lossless=false");
        var withQuality = await ConvertAsync(source, "outputFormat=Webp&quality=10");

        Assert.Equal(omitted, explicitDefaults);
        Assert.True(withQuality.Length < omitted.Length);
    }

    [Fact]
    public async Task Lossless_webp_preserves_pixels_and_is_larger_than_low_quality()
    {
        var source = SampleImages.NoisyPng(48, 48);
        var lossless = await ConvertAsync(source, "outputFormat=Webp&lossless=true");
        var lossy = await ConvertAsync(source, "outputFormat=Webp&quality=10&lossless=false");

        Assert.Equal("image/webp", Image.DetectFormat(lossless).DefaultMimeType);
        Assert.True(lossless.Length > lossy.Length);

        using var original = Image.Load<Rgba32>(source);
        using var decoded = Image.Load<Rgba32>(lossless);
        Assert.Equal(original.Width, decoded.Width);
        Assert.Equal(original.Height, decoded.Height);
        for (var y = 0; y < original.Height; y++)
        {
            for (var x = 0; x < original.Width; x++)
                Assert.Equal(original[x, y], decoded[x, y]);
        }
    }

    [Fact]
    public async Task Quality_outside_1_to_100_is_clamped()
    {
        var source = SampleImages.NoisyPng(24, 24);
        var low = await ConvertAsync(source, "outputFormat=Jpeg&quality=1");
        var clampedLow = await ConvertAsync(source, "outputFormat=Jpeg&quality=0");
        var high = await ConvertAsync(source, "outputFormat=Webp&quality=100");
        var clampedHigh = await ConvertAsync(source, "outputFormat=Webp&quality=1000");

        Assert.Equal(low, clampedLow);
        Assert.Equal(high, clampedHigh);
    }

    [Fact]
    public async Task Quality_is_ignored_for_png()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(8, 8), "photo.png", "outputFormat=Png&quality=10&lossless=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal("image/png", Image.DetectFormat(bytes).DefaultMimeType);
    }

    [Fact]
    public async Task Response_reports_original_size_new_size_and_percent_change()
    {
        var source = SampleImages.NoisyPng(40, 40);
        var response = await ApiClient.ConvertAsync(
            _client, source, "photo.png", "outputFormat=Jpeg&quality=20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        var original = long.Parse(Header(response, ImageSizeReport.OriginalBytesHeader), CultureInfo.InvariantCulture);
        var output = long.Parse(Header(response, ImageSizeReport.OutputBytesHeader), CultureInfo.InvariantCulture);
        var percent = decimal.Parse(
            Header(response, ImageSizeReport.SizeChangePercentHeader),
            CultureInfo.InvariantCulture);
        var width = int.Parse(Header(response, ImageSizeReport.OutputWidthHeader), CultureInfo.InvariantCulture);
        var height = int.Parse(Header(response, ImageSizeReport.OutputHeightHeader), CultureInfo.InvariantCulture);

        Assert.Equal(source.Length, original);
        Assert.Equal(bytes.Length, output);
        Assert.Equal(ImageSizeReport.ChangePercent(original, output), percent);
        Assert.Equal(40, width);
        Assert.Equal(40, height);
        Assert.NotEqual(0, percent);
    }

    private async Task<byte[]> ConvertAsync(byte[] source, string query)
    {
        var response = await ApiClient.ConvertAsync(_client, source, "noise.png", query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync();
    }

    private static string Header(HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues(name, out var values))
            return values.Single();

        Assert.True(response.Content.Headers.TryGetValues(name, out values), $"Missing header {name}.");
        return values!.Single();
    }
}
