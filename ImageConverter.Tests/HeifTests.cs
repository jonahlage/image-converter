using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ImageConverter.Service;
using ImageConverter.Service.Options;
using ImageConverter.Service.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace ImageConverter.Tests;

public class HeifTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;

    public HeifTests(ApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Theory]
    [InlineData("heic")]
    [InlineData("heix")]
    [InlineData("hevc")]
    [InlineData("hevx")]
    [InlineData("mif1")]
    [InlineData("msf1")]
    public void Heif_brands_are_detected_and_avif_is_not(string brand)
    {
        Assert.True(HeifDetector.IsHeif(Ftyp(brand, "mif1")));
        Assert.False(AvifDetector.IsAvif(Ftyp(brand, "mif1")));
    }

    [Fact]
    public void Avif_with_mif1_is_not_treated_as_heif()
    {
        var avif = Ftyp("mif1", "miaf", "avif");
        Assert.True(AvifDetector.IsAvif(avif));
        Assert.False(HeifDetector.IsHeif(avif));
    }

    [Theory]
    [InlineData("Png", "image/png")]
    [InlineData("Jpeg", "image/jpeg")]
    [InlineData("Webp", "image/webp")]
    [InlineData("Avif", "image/avif")]
    public async Task Heic_converts_to_common_output_formats(string format, string mime)
    {
        var response = await ApiClient.ConvertAsync(
            _client, HeifFixtures.MarkedHeic(), "photo.heic", $"outputFormat={format}&quality=85");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(mime, response.Content.Headers.ContentType?.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        if (format == "Avif")
        {
            Assert.Equal("ftyp", Encoding.ASCII.GetString(bytes, 4, 4));
        }
        else
        {
            using var image = Image.Load(bytes);
            Assert.Equal(20, image.Width);
            Assert.Equal(12, image.Height);
        }
    }

    [Fact]
    public async Task Heif_extension_and_heic_brand_decode_to_png()
    {
        var response = await ApiClient.ConvertAsync(
            _client, HeifFixtures.PhotoHeif(), "photo.heif", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load<Rgba32>(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(20, image.Width);
        Assert.Equal(12, image.Height);
        AssertNear(new Rgba32(255, 0, 0, 255), image[3, 4]);
    }

    [Fact]
    public async Task Heic_rotate_flip_crop_and_resize_apply()
    {
        var source = HeifFixtures.MarkedHeic();
        var rotated = await ApiClient.ConvertAsync(_client, source, "photo.heic", "outputFormat=Png&rotate=90");
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        using (var image = Image.Load<Rgba32>(await rotated.Content.ReadAsByteArrayAsync()))
        {
            Assert.Equal(12, image.Width);
            Assert.Equal(20, image.Height);
            AssertNear(new Rgba32(255, 0, 0, 255), image[7, 3]);
        }

        var cropped = await ApiClient.ConvertAsync(
            _client, source, "photo.heic", "outputFormat=Png&cropX=3&cropY=4&cropWidth=1&cropHeight=1");
        Assert.Equal(HttpStatusCode.OK, cropped.StatusCode);
        using (var crop = Image.Load<Rgba32>(await cropped.Content.ReadAsByteArrayAsync()))
        {
            Assert.Equal(1, crop.Width);
            Assert.Equal(1, crop.Height);
            AssertNear(new Rgba32(255, 0, 0, 255), crop[0, 0]);
        }

        var resized = await ApiClient.ConvertAsync(
            _client, source, "photo.heic", "outputFormat=Png&resizeWidth=10&resizeHeight=10");
        Assert.Equal(HttpStatusCode.OK, resized.StatusCode);
        using var fit = Image.Load(await resized.Content.ReadAsByteArrayAsync());
        Assert.Equal(10, fit.Width);
        Assert.Equal(6, fit.Height);
    }

    [Fact]
    public async Task Heic_exif_orientation_is_applied_once()
    {
        var response = await ApiClient.ConvertAsync(
            _client, HeifFixtures.OrientedHeic(), "turned.heic", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load<Rgba32>(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(10, image.Width);
        Assert.Equal(20, image.Height);
        AssertNear(new Rgba32(255, 0, 0, 255), image[9, 0]);
        Assert.Null(image.Metadata.ExifProfile);
    }

    [Fact]
    public async Task Strip_metadata_removes_heic_exif_and_kept_metadata_can_retain_orientation_reset()
    {
        var kept = await ApiClient.ConvertAsync(
            _client, HeifFixtures.OrientedHeic(), "turned.heic", "outputFormat=Jpeg&stripMetadata=false&quality=95");
        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        using (var image = Image.Load(await kept.Content.ReadAsByteArrayAsync()))
        {
            Assert.Equal(10, image.Width);
            Assert.Equal(20, image.Height);
            if (image.Metadata.ExifProfile is { } exif
                && exif.TryGetValue(ExifTag.Orientation, out var orientation))
            {
                Assert.Equal((ushort)1, orientation.Value);
            }
        }

        var stripped = await ApiClient.ConvertAsync(
            _client, HeifFixtures.OrientedHeic(), "turned.heic", "outputFormat=Png");
        Assert.Equal(HttpStatusCode.OK, stripped.StatusCode);
        using var png = Image.Load(await stripped.Content.ReadAsByteArrayAsync());
        Assert.Null(png.Metadata.ExifProfile);
    }

    [Fact]
    public async Task Heic_input_respects_the_source_dimension_cap()
    {
        await using var factory = new ApiFactory().WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
                services.PostConfigure<ImageConversionOptions>(options => options.MaxSourceDimension = 8));
        });
        var response = await ApiClient.ConvertAsync(
            factory.CreateClient(), HeifFixtures.WideHeic(), "wide.heic", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(LocalImageConverterService.DimensionsMessage, await ErrorAsync(response));
    }

    [Fact]
    public async Task Corrupt_heic_is_rejected_without_library_text()
    {
        var corrupt = HeifFixtures.MarkedHeic();
        for (var i = 32; i < corrupt.Length; i++)
            corrupt[i] = 0;

        var response = await ApiClient.ConvertAsync(_client, corrupt, "broken.heic", "outputFormat=Png");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(LocalImageConverterService.UndecodableMessage, body, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Magick", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Batch_zip_accepts_a_heic_alongside_a_png()
    {
        var response = await ApiClient.ConvertBatchAsync(
            _client,
            new[]
            {
                (HeifFixtures.MarkedHeic(), "phone.heic"),
                (SampleImages.Png(6, 4), "ok.png")
            },
            "outputFormat=Webp&quality=80");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Assert.NotNull(zip.GetEntry("phone.webp"));
        Assert.NotNull(zip.GetEntry("ok.webp"));
        Assert.Null(zip.GetEntry(LocalImageConverterService.ErrorsEntryName));
    }

    [Fact]
    public async Task Favicon_pack_accepts_a_heic_input()
    {
        var response = await ApiClient.ConvertAsync(
            _client, HeifFixtures.MarkedHeic(), "icon.heic", "favicon=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Heic_is_not_an_output_format()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(8, 8), "photo.png", "outputFormat=Heic");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("The request is invalid.", body, StringComparison.Ordinal);
    }

    private static byte[] Ftyp(string major, params string[] compatible)
    {
        var size = 16 + (compatible.Length * 4);
        var data = new byte[size];
        data[0] = (byte)(size >> 24);
        data[1] = (byte)(size >> 16);
        data[2] = (byte)(size >> 8);
        data[3] = (byte)size;
        "ftyp"u8.CopyTo(data.AsSpan(4));
        Encoding.ASCII.GetBytes(major).CopyTo(data.AsSpan(8));
        for (var i = 0; i < compatible.Length; i++)
            Encoding.ASCII.GetBytes(compatible[i]).CopyTo(data.AsSpan(16 + (i * 4)));
        return data;
    }

    private static void AssertNear(Rgba32 expected, Rgba32 actual)
    {
        // HEVC fixtures are lossy, so the marked pixel is checked as a red-dominant sample.
        Assert.True(actual.R > 180, $"R {actual.R} vs {expected.R}");
        Assert.True(actual.G < 80, $"G {actual.G} vs {expected.G}");
        Assert.True(actual.B < 80, $"B {actual.B} vs {expected.B}");
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("error").GetString() ?? "";
    }
}
