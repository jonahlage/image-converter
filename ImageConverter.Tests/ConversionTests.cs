using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImageConverter.Service.Options;
using ImageConverter.Service.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;

namespace ImageConverter.Tests;

public class ConversionTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private readonly HttpClient _client;

    public ConversionTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Theory]
    [InlineData("Png", "image/png", ".png")]
    [InlineData("Jpeg", "image/jpeg", ".jpg")]
    [InlineData("Webp", "image/webp", ".webp")]
    [InlineData("Bmp", "image/bmp", ".bmp")]
    [InlineData("Tiff", "image/tiff", ".tiff")]
    public async Task Converts_each_format(string format, string mime, string extension)
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(24, 16), "photo.png", $"outputFormat={format}&jpegQuality=80");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(mime, response.Content.Headers.ContentType?.MediaType);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(mime, Image.DetectFormat(bytes).DefaultMimeType);

        var fileName = response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        Assert.Equal("photo" + extension, fileName);
    }

    [Fact]
    public async Task Accepts_the_numeric_format_the_frontend_sends()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(8, 8), "photo.png", "outputFormat=2");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal("image/webp", Image.DetectFormat(bytes).DefaultMimeType);
    }

    [Fact]
    public async Task Resize_fits_inside_the_box_and_keeps_aspect_ratio()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(32, 16), "photo.png", "outputFormat=Png&resizeWidth=10&resizeHeight=10");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(10, image.Width);
        Assert.Equal(5, image.Height);
    }

    [Fact]
    public async Task Resize_one_side_preserves_aspect_ratio()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(32, 16), "photo.png", "outputFormat=Png&resizeWidth=16");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(16, image.Width);
        Assert.Equal(8, image.Height);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public async Task Jpeg_quality_outside_1_to_100_is_clamped(int quality)
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(12, 12), "photo.png", $"outputFormat=Jpeg&jpegQuality={quality}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal("image/jpeg", Image.DetectFormat(bytes).DefaultMimeType);
    }

    [Theory]
    [InlineData("resizeWidth=0")]
    [InlineData("resizeWidth=-4")]
    [InlineData("resizeHeight=0")]
    public async Task Non_positive_resize_is_rejected(string query)
    {
        var body = await PostError(query);
        Assert.Equal(LocalImageConverterService.ResizePositiveMessage, body);
    }

    [Fact]
    public async Task Huge_resize_target_is_rejected()
    {
        var body = await PostError("outputFormat=Png&resizeWidth=6000&resizeHeight=6000");
        Assert.Equal(LocalImageConverterService.ResizeTooLargeMessage, body);
    }

    [Fact]
    public async Task Source_dimension_limit_is_enforced()
    {
        await using var factory = WithLimits(options => options.MaxSourceDimension = 8);
        var response = await ApiClient.ConvertAsync(
            factory.CreateClient(), SampleImages.Png(16, 16), "photo.png", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(LocalImageConverterService.DimensionsMessage, await ErrorAsync(response));
    }

    [Fact]
    public async Task Source_pixel_limit_is_enforced()
    {
        await using var factory = WithLimits(options =>
        {
            options.MaxSourceDimension = 1000;
            options.MaxSourcePixels = 100;
        });
        var response = await ApiClient.ConvertAsync(
            factory.CreateClient(), SampleImages.Png(20, 20), "photo.png", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(LocalImageConverterService.DimensionsMessage, await ErrorAsync(response));
    }

    [Fact]
    public async Task Upload_size_limit_is_enforced()
    {
        await using var factory = WithLimits(options => options.MaxUploadBytes = 30);
        var response = await ApiClient.ConvertAsync(
            factory.CreateClient(), SampleImages.Png(16, 16), "photo.png", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(LocalImageConverterService.TooLargeMessage, await ErrorAsync(response));
    }

    [Fact]
    public async Task Header_that_claims_a_huge_bitmap_is_rejected_without_its_exception_text()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.PngHeader(100_000, 100_000), "bomb.png", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
        Assert.DoesNotContain("SixLabors", body, StringComparison.Ordinal);
        Assert.Contains(LocalImageConverterService.DimensionsMessage, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Non_image_does_not_return_exception_text()
    {
        var response = await ApiClient.ConvertAsync(
            _client, "not an image"u8.ToArray(), "notes.txt", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(LocalImageConverterService.UnrecognizedMessage, body, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
        Assert.DoesNotContain("SixLabors", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Download_name_drops_paths_and_header_characters()
    {
        var response = await ApiClient.ConvertAsync(
            _client,
            SampleImages.Png(8, 8),
            "../../evil.png",
            "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = string.Join(" ", response.Content.Headers.GetValues("Content-Disposition"));
        Assert.DoesNotContain("\r", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("..", raw, StringComparison.Ordinal);
        Assert.Contains("evil.png", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Empty_upload_is_rejected()
    {
        var response = await ApiClient.ConvertAsync(_client, Array.Empty<byte>(), "empty.png", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(LocalImageConverterService.NoFileMessage, body, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_file_field_does_not_leak_a_binding_exception()
    {
        var response = await _client.PostAsync(
            "/image-converter/local/convert", new MultipartFormDataContent());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(StartupMessage(), body, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_format_value_does_not_leak_a_binding_exception()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(8, 8), "photo.png", "outputFormat=nope");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(StartupMessage(), body, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
    }

    private async Task<string> PostError(string query)
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(16, 16), "photo.png", query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return await ErrorAsync(response);
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("error").GetString() ?? "";
    }

    private static string StartupMessage() => ImageConverter.API.StartupHelperExtension.InvalidRequestMessage;

    private static WebApplicationFactory<Program> WithLimits(Action<ImageConversionOptions> configure) =>
        new ApiFactory().WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services => services.PostConfigure(configure));
        });
}
