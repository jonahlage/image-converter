using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using ImageConverter.Service.Services;

namespace ImageConverter.Tests;

public class TransformTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;

    public TransformTests(ApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Exif_orientation_is_applied_before_encoding()
    {
        var source = SampleImages.OrientedPng();
        using (var original = Image.Load<Rgba32>(source))
        {
            Assert.Equal(20, original.Width);
            Assert.Equal(10, original.Height);
            Assert.True(original.Metadata.ExifProfile!.TryGetValue(ExifTag.Orientation, out IExifValue<ushort>? orientation));
            Assert.Equal((ushort)6, orientation!.Value);
        }

        var response = await ApiClient.ConvertAsync(_client, source, "turned.png", "outputFormat=Png");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load<Rgba32>(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(10, image.Width);
        Assert.Equal(20, image.Height);
        Assert.Equal(SampleImages.Mark, image[9, 0]);
        Assert.Equal(SampleImages.Background, image[0, 0]);
        Assert.Null(image.Metadata.ExifProfile);
    }

    [Fact]
    public async Task Kept_metadata_records_normal_orientation_after_auto_orient()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.OrientedPng(), "turned.png", "outputFormat=Png&stripMetadata=false");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load<Rgba32>(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(10, image.Width);
        Assert.Equal(20, image.Height);
        Assert.Equal(SampleImages.Mark, image[9, 0]);
        Assert.True(image.Metadata.ExifProfile!.TryGetValue(ExifTag.Orientation, out IExifValue<ushort>? orientation));
        Assert.Equal((ushort)1, orientation!.Value);
        Assert.True(image.Metadata.ExifProfile.TryGetValue(ExifTag.Software, out IExifValue<string>? software));
        Assert.Equal(SampleImages.SecretSoftware, software!.Value);
    }

    [Theory]
    [InlineData(90, 16, 32, 15, 0)]
    [InlineData(180, 32, 16, 31, 15)]
    [InlineData(270, 16, 32, 0, 31)]
    public async Task Rotate_changes_dimensions_and_moves_the_marked_pixel(
        int degrees, int width, int height, int markX, int markY)
    {
        var response = await ApiClient.ConvertAsync(
            _client,
            SampleImages.MarkedPng(32, 16, 0, 0),
            "photo.png",
            $"outputFormat=Png&rotate={degrees}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load<Rgba32>(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(width, image.Width);
        Assert.Equal(height, image.Height);
        Assert.Equal(SampleImages.Mark, image[markX, markY]);
    }

    [Fact]
    public async Task Rotate_zero_leaves_the_image_unchanged()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.MarkedPng(12, 8, 1, 2), "photo.png", "outputFormat=Png&rotate=0");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load<Rgba32>(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(12, image.Width);
        Assert.Equal(8, image.Height);
        Assert.Equal(SampleImages.Mark, image[1, 2]);
    }

    [Fact]
    public async Task Invalid_rotate_is_rejected()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(8, 8), "photo.png", "outputFormat=Png&rotate=45");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(LocalImageConverterService.RotateMessage, await ErrorAsync(response));
    }

    [Fact]
    public async Task Flip_horizontal_and_vertical_move_the_marked_pixel()
    {
        using (var horizontal = await ConvertPng(SampleImages.MarkedPng(8, 4, 0, 1), "flipHorizontal=true"))
        {
            Assert.Equal(SampleImages.Mark, horizontal[7, 1]);
            Assert.Equal(SampleImages.Background, horizontal[0, 1]);
        }

        using (var vertical = await ConvertPng(SampleImages.MarkedPng(8, 4, 1, 0), "flipVertical=true"))
            Assert.Equal(SampleImages.Mark, vertical[1, 3]);
    }

    [Fact]
    public async Task Crop_after_rotate_uses_the_rotated_bounds()
    {
        var response = await ApiClient.ConvertAsync(
            _client,
            SampleImages.MarkedPng(32, 16, 0, 0),
            "photo.png",
            "outputFormat=Png&rotate=90&cropX=2&cropY=4&cropWidth=10&cropHeight=8");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load<Rgba32>(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(10, image.Width);
        Assert.Equal(8, image.Height);
    }

    [Fact]
    public async Task Resize_uses_the_cropped_aspect_ratio()
    {
        var response = await ApiClient.ConvertAsync(
            _client,
            SampleImages.Png(32, 16),
            "photo.png",
            "outputFormat=Png&cropX=0&cropY=0&cropWidth=16&cropHeight=16&resizeWidth=8");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(8, image.Width);
        Assert.Equal(8, image.Height);
    }

    [Fact]
    public async Task Crop_outside_the_image_is_rejected()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(8, 8), "photo.png", "outputFormat=Png&cropX=0&cropY=0&cropWidth=9&cropHeight=8");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(LocalImageConverterService.CropBoundsMessage, await ErrorAsync(response));
    }

    [Fact]
    public async Task Partial_crop_is_rejected()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(8, 8), "photo.png", "outputFormat=Png&cropX=1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(LocalImageConverterService.CropIncompleteMessage, await ErrorAsync(response));
    }

    private async Task<Image<Rgba32>> ConvertPng(byte[] source, string query)
    {
        var response = await ApiClient.ConvertAsync(_client, source, "photo.png", "outputFormat=Png&" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Image.Load<Rgba32>(await response.Content.ReadAsByteArrayAsync());
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("error").GetString() ?? "";
    }
}
