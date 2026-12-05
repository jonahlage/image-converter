using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ImageConverter.API;
using ImageConverter.Model.Dtos;
using ImageConverter.Model.Enums;
using ImageConverter.Service.Options;
using ImageConverter.Service.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;

namespace ImageConverter.Tests;

public class BatchTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private readonly HttpClient _client;

    public BatchTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Batch_returns_a_zip_of_every_image()
    {
        var response = await ApiClient.ConvertBatchAsync(
            _client,
            new[]
            {
                (SampleImages.Png(12, 8), "one.png"),
                (SampleImages.Png(8, 12), "two.png")
            },
            "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(BatchZipResult.ContentTypeValue, response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(
            BatchZipResult.DownloadName,
            response.Content.Headers.ContentDisposition?.FileNameStar
                ?? response.Content.Headers.ContentDisposition?.FileName,
            StringComparison.Ordinal);

        using var zip = await ReadZipAsync(response);
        Assert.Equal(2, zip.Entries.Count);
        Assert.Contains(zip.Entries, entry => entry.Name == "one.png");
        Assert.Contains(zip.Entries, entry => entry.Name == "two.png");
        Assert.DoesNotContain(zip.Entries, entry => entry.Name == LocalImageConverterService.ErrorsEntryName);

        await using var one = zip.GetEntry("one.png")!.Open();
        using var image = await Image.LoadAsync(one);
        Assert.Equal(12, image.Width);
        Assert.Equal(8, image.Height);
    }

    [Fact]
    public async Task Duplicate_names_get_a_numeric_suffix()
    {
        var response = await ApiClient.ConvertBatchAsync(
            _client,
            new[]
            {
                (SampleImages.Png(4, 4), "photo.png"),
                (SampleImages.Png(5, 5), "photo.png")
            },
            "outputFormat=Jpeg&quality=80");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var zip = await ReadZipAsync(response);
        var names = zip.Entries.Select(entry => entry.Name).OrderBy(name => name).ToArray();
        Assert.Equal(new[] { "photo-2.jpg", "photo.jpg" }, names);
        foreach (var entry in zip.Entries)
        {
            await using var stream = entry.Open();
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            Assert.Equal("image/jpeg", Image.DetectFormat(memory.ToArray()).DefaultMimeType);
        }
    }

    [Fact]
    public async Task More_than_20_files_is_rejected()
    {
        var files = Enumerable.Range(0, 21)
            .Select(i => (SampleImages.Png(2, 2), $"img-{i}.png"))
            .ToArray();
        var response = await ApiClient.ConvertBatchAsync(_client, files, "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(LocalImageConverterService.TooManyFilesMessage(20), await ErrorAsync(response));
    }

    [Fact]
    public async Task Batch_over_the_total_size_limit_is_rejected()
    {
        var png = SampleImages.Png(8, 8);
        await using var factory = WithLimits(options => options.MaxBatchBytes = png.Length);
        var response = await ApiClient.ConvertBatchAsync(
            factory.CreateClient(),
            new[] { (png, "a.png"), (png, "b.png") },
            "outputFormat=Png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            LocalImageConverterService.BatchTooLargeMessage(png.Length),
            await ErrorAsync(response));
    }

    [Fact]
    public async Task Empty_batch_is_rejected()
    {
        using var content = new MultipartFormDataContent();
        content.Add(new StringContent("none"), "note");
        var response = await _client.PostAsync(
            "/image-converter/local/convert/batch?outputFormat=Png", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(LocalImageConverterService.NoFilesMessage, await ErrorAsync(response));
    }

    [Fact]
    public async Task A_failing_file_is_listed_and_the_rest_are_converted()
    {
        var response = await ApiClient.ConvertBatchAsync(
            _client,
            new[]
            {
                (SampleImages.Png(10, 6), "photo.png"),
                ("not an image"u8.ToArray(), "notes.txt")
            },
            "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var zip = await ReadZipAsync(response);
        Assert.Contains(zip.Entries, entry => entry.Name == "photo.png");
        var errors = await ReadEntryAsync(zip, LocalImageConverterService.ErrorsEntryName);
        Assert.Contains("notes.txt: " + LocalImageConverterService.UnrecognizedMessage, errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("SixLabors", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Per_image_limits_still_apply_inside_a_batch()
    {
        var small = SampleImages.Png(4, 4);
        var wide = SampleImages.Png(12, 12);
        var oversized = new byte[wide.Length + 32];
        Assert.True(small.Length <= wide.Length);

        await using var factory = WithLimits(options =>
        {
            options.MaxUploadBytes = wide.Length;
            options.MaxSourceDimension = 8;
        });
        var response = await ApiClient.ConvertBatchAsync(
            factory.CreateClient(),
            new[]
            {
                (small, "ok.png"),
                (oversized, "too-big.bin"),
                (wide, "too-wide.png")
            },
            "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var zip = await ReadZipAsync(response);
        Assert.Contains(zip.Entries, entry => entry.Name == "ok.png");
        var errors = await ReadEntryAsync(zip, LocalImageConverterService.ErrorsEntryName);
        Assert.Contains("too-big.bin: " + LocalImageConverterService.TooLargeMessage, errors, StringComparison.Ordinal);
        Assert.Contains("too-wide.png: " + LocalImageConverterService.DimensionsMessage, errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Batch_streams_to_a_non_seekable_destination()
    {
        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ILocalImageConverterService>();
        var files = new IFormFile[]
        {
            FormFile(SampleImages.Png(6, 4), "a.png"),
            FormFile(SampleImages.Png(4, 6), "b.png")
        };
        var buffer = new MemoryStream();
        await service.WriteBatchAsync(
            files,
            new ImageConvertSettings { OutputFormat = ImageOutputFormat.Png },
            new WriteOnlyStream(buffer));

        buffer.Position = 0;
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        Assert.Equal(new[] { "a.png", "b.png" }, zip.Entries.Select(entry => entry.Name).ToArray());
    }

    private static async Task<ZipArchive> ReadZipAsync(HttpResponseMessage response)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        return new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
    }

    private static async Task<string> ReadEntryAsync(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);
        Assert.NotNull(entry);
        await using var stream = entry!.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync();
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("error").GetString() ?? "";
    }

    private static FormFile FormFile(byte[] bytes, string name)
    {
        var stream = new MemoryStream(bytes);
        return new FormFile(stream, 0, bytes.Length, "files", name)
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/png"
        };
    }

    private static WebApplicationFactory<Program> WithLimits(Action<ImageConversionOptions> configure) =>
        new ApiFactory().WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services => services.PostConfigure(configure));
        });

    private sealed class WriteOnlyStream : Stream
    {
        private readonly Stream _inner;

        public WriteOnlyStream(Stream inner) => _inner = inner;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.WriteAsync(buffer, cancellationToken);
    }
}
