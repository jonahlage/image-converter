using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImageConverter.Service;
using ImageConverter.Service.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace ImageConverter.Tests;

public class FormatTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;

    public FormatTests(ApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Theory]
    [InlineData("Gif", "image/gif", ".gif")]
    [InlineData("Tga", "image/tga", ".tga")]
    [InlineData("Qoi", "image/qoi", ".qoi")]
    public async Task Encodes_each_new_format(string format, string mime, string extension)
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.MarkedPng(18, 10, 2, 3), "photo.png", $"outputFormat={format}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(mime, response.Content.Headers.ContentType?.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(mime, Image.DetectFormat(bytes).DefaultMimeType);
        var fileName = response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        Assert.Equal("photo" + extension, fileName);
        using var image = Image.Load(bytes);
        Assert.Equal(18, image.Width);
        Assert.Equal(10, image.Height);
    }

    [Theory]
    [InlineData("Gif")]
    [InlineData("Tga")]
    [InlineData("Qoi")]
    public async Task Decodes_each_new_format_back_to_png(string format)
    {
        var encoded = await EncodeAsync(SampleImages.MarkedPng(14, 9, 1, 1), format);
        var response = await ApiClient.ConvertAsync(_client, encoded, "photo." + format.ToLowerInvariant(), "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(14, image.Width);
        Assert.Equal(9, image.Height);
        Assert.Equal("image/png", image.Metadata.DecodedImageFormat?.DefaultMimeType);
    }

    [Fact]
    public async Task Qoi_and_tga_round_trip_pixels()
    {
        var source = SampleImages.MarkedPng(12, 8, 4, 2);
        foreach (var format in new[] { "Qoi", "Tga" })
        {
            var encoded = await EncodeAsync(source, format);
            using var decoded = Image.Load<Rgba32>(encoded);
            using var original = Image.Load<Rgba32>(source);
            Assert.Equal(original.Width, decoded.Width);
            Assert.Equal(original.Height, decoded.Height);
            for (var y = 0; y < original.Height; y++)
            {
                for (var x = 0; x < original.Width; x++)
                    Assert.Equal(original[x, y], decoded[x, y]);
            }
        }
    }

    [Fact]
    public async Task Ico_is_not_a_built_in_output_format()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.Png(8, 8), "photo.png", "outputFormat=Ico");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("The request is invalid.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Favicon_zip_contains_the_icon_set()
    {
        var response = await ApiClient.ConvertAsync(
            _client, SampleImages.MarkedPng(64, 40, 0, 0), "photo.png", "favicon=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
        var disposition = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName;
        Assert.Contains("photo-favicon.zip", disposition, StringComparison.Ordinal);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Assert.Equal(
            new[]
            {
                FaviconPack.AppleTouchName,
                FaviconPack.IcoName,
                FaviconPack.Icon192Name,
                FaviconPack.Icon512Name
            },
            zip.Entries.Select(entry => entry.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());

        await AssertPngAsync(zip, FaviconPack.AppleTouchName, 180);
        await AssertPngAsync(zip, FaviconPack.Icon192Name, 192);
        await AssertPngAsync(zip, FaviconPack.Icon512Name, 512);
        await AssertIcoAsync(zip);
    }

    [Fact]
    public async Task Batch_rejects_a_favicon_pack()
    {
        var response = await ApiClient.ConvertBatchAsync(
            _client,
            new[] { (SampleImages.Png(8, 8), "photo.png") },
            "favicon=true");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(LocalImageConverterService.FaviconBatchMessage, body.GetProperty("error").GetString());
    }

    private async Task<byte[]> EncodeAsync(byte[] png, string format)
    {
        var response = await ApiClient.ConvertAsync(_client, png, "photo.png", "outputFormat=" + format);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync();
    }

    private static async Task AssertPngAsync(ZipArchive zip, string name, int size)
    {
        var entry = zip.GetEntry(name);
        Assert.NotNull(entry);
        await using var stream = entry!.Open();
        using var image = await Image.LoadAsync(stream);
        Assert.Equal(size, image.Width);
        Assert.Equal(size, image.Height);
        Assert.Equal("image/png", image.Metadata.DecodedImageFormat?.DefaultMimeType);
    }

    private static async Task AssertIcoAsync(ZipArchive zip)
    {
        var entry = zip.GetEntry(FaviconPack.IcoName);
        Assert.NotNull(entry);
        await using var stream = entry!.Open();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        var ico = memory.ToArray();
        Assert.Equal((ushort)0, BitConverter.ToUInt16(ico, 0));
        Assert.Equal((ushort)1, BitConverter.ToUInt16(ico, 2));
        Assert.Equal((ushort)3, BitConverter.ToUInt16(ico, 4));
        var sizes = new[] { 16, 32, 48 };
        for (var i = 0; i < sizes.Length; i++)
        {
            var entryOffset = 6 + (i * 16);
            Assert.Equal(sizes[i], ico[entryOffset]);
            Assert.Equal(sizes[i], ico[entryOffset + 1]);
            var length = BitConverter.ToInt32(ico, entryOffset + 8);
            var offset = BitConverter.ToInt32(ico, entryOffset + 12);
            Assert.Equal(0x89, ico[offset]);
            Assert.Equal((byte)'P', ico[offset + 1]);
            using var image = Image.Load(ico.AsSpan(offset, length));
            Assert.Equal(sizes[i], image.Width);
            Assert.Equal(sizes[i], image.Height);
        }
    }
}
