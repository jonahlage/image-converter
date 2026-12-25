using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ImageConverter.Model.Enums;
using ImageConverter.Service;
using ImageConverter.Service.Options;
using ImageConverter.Service.Services;
using ImageMagick;
using ImageMagick.Formats;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace ImageConverter.Tests;

public class AvifTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;

    public AvifTests(ApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public void Avif_is_output_format_8()
    {
        Assert.Equal(8, (int)ImageOutputFormat.Avif);
        Assert.Equal(TimeSpan.FromSeconds(60), AvifMagickBridge.EncodeTimeout);
        Assert.Equal(6, AvifMagickBridge.EncodeSpeed);
    }

    [Fact]
    public void Startup_caps_magick_to_the_image_conversion_limits()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var pixels = (ulong)Math.Max(new ImageConversionOptions().MaxSourcePixels, new ImageConversionOptions().MaxResizePixels);
        Assert.Equal(8192UL, ResourceLimits.Width);
        Assert.Equal(8192UL, ResourceLimits.Height);
        Assert.Equal(pixels, ResourceLimits.Area);
        var budget = AvifMagickBridge.MemoryBudgetBytes(pixels);
        Assert.Equal(budget, ResourceLimits.Memory);
        Assert.Equal(budget, ResourceLimits.Disk);
    }

    [Fact]
    public async Task Png_to_avif_returns_an_avif_file()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.MarkedPng(18, 10, 2, 3), "photo.png", "outputFormat=Avif&quality=85");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/avif", response.Content.Headers.ContentType?.MediaType);
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        Assert.Equal("photo.avif", fileName);
        Assert.Equal("18", Header(response, "X-Output-Width"));
        Assert.Equal("10", Header(response, "X-Output-Height"));

        var bytes = await response.Content.ReadAsByteArrayAsync();
        AssertAvifBrand(bytes);
        Assert.Equal(bytes.Length.ToString(), Header(response, "X-Output-Bytes"));
    }

    [Fact]
    public async Task Numeric_output_format_8_encodes_avif()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(8, 6), "photo.png", "outputFormat=8&quality=80");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/avif", response.Content.Headers.ContentType?.MediaType);
        AssertAvifBrand(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Avif_round_trips_dimensions_and_a_marked_pixel()
    {
        var source = SampleImages.MarkedPng(20, 12, 3, 4);
        var avif = AvifFrom(source);
        var response = await ApiClient.ConvertAsync(_client, avif, "photo.avif", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load<Rgba32>(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(20, image.Width);
        Assert.Equal(12, image.Height);
        AssertNear(SampleImages.Mark, image[3, 4]);
        AssertNear(SampleImages.Background, image[0, 0]);
    }

    [Fact]
    public async Task Lower_quality_produces_a_smaller_avif()
    {
        var source = SampleImages.NoisyPng(64, 48);
        var small = await ConvertAsync(source, "outputFormat=Avif&quality=50");
        var large = await ConvertAsync(source, "outputFormat=Avif&quality=90");

        AssertAvifBrand(small);
        AssertAvifBrand(large);
        Assert.True(small.Length < large.Length, $"q=50 was {small.Length} bytes, q=90 was {large.Length}.");
    }

    [Fact]
    public async Task Omitted_quality_defaults_to_85_and_ignores_jpeg_quality()
    {
        var source = SampleImages.NoisyPng(32, 24);
        var omitted = await ConvertAsync(source, "outputFormat=Avif");
        var explicitDefault = await ConvertAsync(source, "outputFormat=Avif&quality=85");
        var jpegQuality = await ConvertAsync(source, "outputFormat=Avif&jpegQuality=10");
        var lower = await ConvertAsync(source, "outputFormat=Avif&quality=40");

        Assert.Equal(explicitDefault, omitted);
        Assert.Equal(explicitDefault, jpegQuality);
        Assert.True(lower.Length < omitted.Length);
    }

    [Theory]
    [InlineData("outputFormat=Avif&lossless=true", true)]
    [InlineData("outputFormat=Avif&quality=100", false)]
    public async Task Lossless_and_quality_100_avif_decode(string query, bool expectMarkedPixel)
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.MarkedPng(16, 12, 1, 2), "photo.png", query);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var avif = await response.Content.ReadAsByteArrayAsync();
        AssertAvifBrand(avif);

        var roundTrip = await ApiClient.ConvertAsync(_client, avif, "photo.avif", "outputFormat=Png");
        Assert.Equal(HttpStatusCode.OK, roundTrip.StatusCode);
        using var image = Image.Load<Rgba32>(await roundTrip.Content.ReadAsByteArrayAsync());
        Assert.Equal(16, image.Width);
        Assert.Equal(12, image.Height);
        if (expectMarkedPixel)
            AssertNear(SampleImages.Mark, image[1, 2]);
    }

    [Fact]
    public async Task Strip_metadata_drops_exif_and_xmp_and_keeps_icc()
    {
        var avif = TaggedAvif();
        AssertSourceProfiles(avif);

        var response = await ApiClient.ConvertAsync(_client, avif, "tagged.avif", "outputFormat=Png");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var png = await response.Content.ReadAsByteArrayAsync();
        using var image = Image.Load(png);
        Assert.Null(image.Metadata.ExifProfile);
        Assert.Null(image.Metadata.XmpProfile);
        Assert.NotNull(image.Metadata.IccProfile);
        Assert.NotEmpty(image.Metadata.IccProfile!.ToByteArray());
        var text = Encoding.ASCII.GetString(png);
        Assert.DoesNotContain(SampleImages.SecretSoftware, text, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleImages.SecretTitle, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Kept_metadata_passes_exif_and_xmp_through_avif()
    {
        var avif = TaggedAvif();
        var response = await ApiClient.ConvertAsync(
            _client, avif, "tagged.avif", "outputFormat=Avif&quality=90&stripMetadata=false");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var encoded = await response.Content.ReadAsByteArrayAsync();
        using var image = new MagickImage(encoded);
        Assert.Equal(SampleImages.SecretSoftware, image.GetExifProfile()?.GetValue(ExifTag.Software)?.Value);
        var xmp = image.GetXmpProfile()?.ToByteArray();
        Assert.NotNull(xmp);
        Assert.Contains(SampleImages.SecretTitle, Encoding.UTF8.GetString(xmp), StringComparison.Ordinal);
        Assert.NotNull(image.GetColorProfile());
    }

    [Fact]
    public async Task Strip_metadata_on_avif_output_drops_exif_and_xmp()
    {
        var response = await ApiClient.ConvertAsync(
            _client, TaggedAvif(), "tagged.avif", "outputFormat=Avif&quality=90");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var encoded = await response.Content.ReadAsByteArrayAsync();
        using var image = new MagickImage(encoded);
        Assert.NotEqual(SampleImages.SecretSoftware, image.GetExifProfile()?.GetValue(ExifTag.Software)?.Value);
        var xmp = image.GetXmpProfile()?.ToByteArray();
        Assert.DoesNotContain(SampleImages.SecretTitle, Encoding.UTF8.GetString(xmp ?? []), StringComparison.Ordinal);
        Assert.NotNull(image.GetColorProfile());
        Assert.DoesNotContain(SampleImages.SecretSoftware, Encoding.ASCII.GetString(encoded), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Avif_input_respects_rotate_and_crop()
    {
        var avif = AvifFrom(SampleImages.MarkedPng(32, 16, 0, 0));
        var rotated = await ApiClient.ConvertAsync(_client, avif, "photo.avif", "outputFormat=Png&rotate=90");
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        using (var image = Image.Load<Rgba32>(await rotated.Content.ReadAsByteArrayAsync()))
        {
            Assert.Equal(16, image.Width);
            Assert.Equal(32, image.Height);
            AssertNear(SampleImages.Mark, image[15, 0]);
        }

        var cropped = await ApiClient.ConvertAsync(
            _client, avif, "photo.avif", "outputFormat=Png&cropX=0&cropY=0&cropWidth=5&cropHeight=4");
        Assert.Equal(HttpStatusCode.OK, cropped.StatusCode);
        using var crop = Image.Load<Rgba32>(await cropped.Content.ReadAsByteArrayAsync());
        Assert.Equal(5, crop.Width);
        Assert.Equal(4, crop.Height);
        AssertNear(SampleImages.Mark, crop[0, 0]);
    }

    [Fact]
    public async Task Avif_input_respects_the_source_dimension_cap()
    {
        await using var factory = WithLimits(options => options.MaxSourceDimension = 8);
        var response = await ApiClient.ConvertAsync(
            factory.CreateClient(),
            AvifFrom(SampleImages.Png(12, 10)),
            "wide.avif",
            "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(LocalImageConverterService.DimensionsMessage, await ErrorAsync(response));
    }

    [Theory]
    [InlineData("avif")]
    [InlineData("avis")]
    [InlineData("avio")]
    public async Task Truncated_avif_brand_is_undecodable(string brand)
    {
        var response = await ApiClient.ConvertAsync(
            _client, Ftyp(brand, "mif1"), "broken.avif", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(LocalImageConverterService.UndecodableMessage, body, StringComparison.Ordinal);
        AssertNoLibraryLeak(body);
    }

    [Theory]
    [InlineData("heic", "mif1")]
    [InlineData("mif1", "heic")]
    public async Task Truncated_heic_brand_is_undecodable(string major, string compatible)
    {
        var response = await ApiClient.ConvertAsync(
            _client, Ftyp(major, compatible), "photo.heic", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(LocalImageConverterService.UndecodableMessage, body, StringComparison.Ordinal);
        Assert.DoesNotContain(LocalImageConverterService.UnrecognizedMessage, body, StringComparison.Ordinal);
        AssertNoLibraryLeak(body);
    }

    [Fact]
    public async Task Non_image_ftyp_stays_unrecognized()
    {
        var response = await ApiClient.ConvertAsync(
            _client, Ftyp("isom", "mp41"), "clip.mp4", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(LocalImageConverterService.UnrecognizedMessage, body, StringComparison.Ordinal);
        AssertNoLibraryLeak(body);
    }

    [Fact]
    public async Task Compatible_avif_brand_is_not_treated_as_unknown()
    {
        var response = await ApiClient.ConvertAsync(
            _client, Ftyp("mif1", "miaf", "avif"), "photo.avif", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(LocalImageConverterService.UndecodableMessage, body, StringComparison.Ordinal);
        Assert.DoesNotContain(LocalImageConverterService.UnrecognizedMessage, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Batch_keeps_a_successful_avif_when_another_file_fails()
    {
        var response = await ApiClient.ConvertBatchAsync(
            _client,
            new[]
            {
                (SampleImages.Png(10, 8), "ok.png"),
                (Ftyp("avif", "mif1"), "broken.avif")
            },
            "outputFormat=Avif&quality=70");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes), System.IO.Compression.ZipArchiveMode.Read);
        var avif = zip.GetEntry("ok.avif");
        Assert.NotNull(avif);
        await using var entry = avif!.Open();
        using var memory = new MemoryStream();
        await entry.CopyToAsync(memory);
        AssertAvifBrand(memory.ToArray());

        var errorsEntry = zip.GetEntry(LocalImageConverterService.ErrorsEntryName);
        Assert.NotNull(errorsEntry);
        using var reader = new StreamReader(errorsEntry!.Open(), Encoding.UTF8);
        var errors = await reader.ReadToEndAsync();
        Assert.Contains("broken.avif: " + LocalImageConverterService.UndecodableMessage, errors, StringComparison.Ordinal);
        AssertNoLibraryLeak(errors);
    }

    [Fact]
    public async Task Encode_timeout_fails_that_image_and_a_cancelled_request_does_not()
    {
        var pending = new TaskCompletionSource<int>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var timedOut = await Assert.ThrowsAsync<AvifConversionException>(() =>
            AvifMagickBridge.WaitAsync(pending.Task, timeout.Token, CancellationToken.None));
        Assert.Equal(AvifFailure.Timeout, timedOut.Failure);
        Assert.Equal(
            LocalImageConverterService.AvifEncodeTimeoutMessage,
            "AVIF encoding timed out.");

        var done = Task.FromResult(7);
        using var alreadyCancelled = new CancellationTokenSource();
        alreadyCancelled.Cancel();
        Assert.Equal(7, await AvifMagickBridge.WaitAsync(done, alreadyCancelled.Token, CancellationToken.None));

        var blocked = new TaskCompletionSource<int>();
        using var request = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
        request.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AvifMagickBridge.WaitAsync(blocked.Task, linked.Token, request.Token));
    }

    [Fact]
    public async Task Favicon_pack_still_accepts_an_avif_input()
    {
        var response = await ApiClient.ConvertAsync(
            _client, AvifFrom(SampleImages.Png(24, 24)), "icon.avif", "favicon=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
    }

    private async Task<byte[]> ConvertAsync(byte[] source, string query)
    {
        var response = await ApiClient.ConvertAsync(_client, source, "noise.png", query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync();
    }

    private static byte[] AvifFrom(byte[] image, uint quality = 100)
    {
        using var source = new MagickImage(image);
        source.Quality = quality;
        source.Settings.SetDefines(new HeicWriteDefines
        {
            Speed = AvifMagickBridge.EncodeSpeed,
            Chroma = HeicChroma.Chroma444
        });
        using var stream = new MemoryStream();
        source.Write(stream, MagickFormat.Avif);
        return stream.ToArray();
    }

    private static byte[] TaggedAvif()
    {
        var jpeg = SampleImages.TaggedJpeg(out _);
        using var source = new MagickImage(jpeg);
        source.Quality = 90;
        source.Settings.SetDefines(new HeicWriteDefines { Speed = AvifMagickBridge.EncodeSpeed });
        using var stream = new MemoryStream();
        source.Write(stream, MagickFormat.Avif);
        return stream.ToArray();
    }

    private static void AssertSourceProfiles(byte[] avif)
    {
        using var image = new MagickImage(avif);
        Assert.Equal(SampleImages.SecretSoftware, image.GetExifProfile()?.GetValue(ExifTag.Software)?.Value);
        var xmp = image.GetXmpProfile()?.ToByteArray();
        Assert.NotNull(xmp);
        Assert.Contains(SampleImages.SecretTitle, Encoding.UTF8.GetString(xmp), StringComparison.Ordinal);
        Assert.NotNull(image.GetColorProfile());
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

    private static void AssertAvifBrand(byte[] data)
    {
        Assert.True(data.Length > 12);
        Assert.Equal("ftyp", Encoding.ASCII.GetString(data, 4, 4));
        Assert.Contains(
            "avif",
            Encoding.ASCII.GetString(data, 8, Math.Min(64, data.Length - 8)),
            StringComparison.Ordinal);
    }

    private static void AssertNear(Rgba32 expected, Rgba32 actual)
    {
        Assert.True(Math.Abs(expected.R - actual.R) <= 8, $"R {actual.R} vs {expected.R}");
        Assert.True(Math.Abs(expected.G - actual.G) <= 8, $"G {actual.G} vs {expected.G}");
        Assert.True(Math.Abs(expected.B - actual.B) <= 8, $"B {actual.B} vs {expected.B}");
    }

    private static void AssertNoLibraryLeak(string body)
    {
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Magick", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ImageMagick", body, StringComparison.Ordinal);
    }

    private static string Header(HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues(name, out var values))
            return values.Single();

        Assert.True(response.Content.Headers.TryGetValues(name, out values), $"Missing header {name}.");
        return values!.Single();
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("error").GetString() ?? "";
    }

    private static WebApplicationFactory<Program> WithLimits(Action<ImageConversionOptions> configure) =>
        new ApiFactory().WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services => services.PostConfigure(configure));
        });
}
