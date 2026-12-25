using System.IO.Compression;
using System.Net;
using System.Text;
using ImageConverter.Model.Dtos;
using ImageConverter.Model.Enums;
using ImageConverter.Service.Options;
using ImageConverter.Service.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;

namespace ImageConverter.Tests;

public class ParallelBatchTests
{
    [Fact]
    public async Task Multi_file_batch_converts_every_image_in_parallel()
    {
        await using var factory = WithParallelism(4);
        var response = await ApiClient.ConvertBatchAsync(
            factory.CreateClient(),
            new[]
            {
                (SampleImages.Png(12, 8), "one.png"),
                (SampleImages.Png(8, 12), "two.png"),
                (SampleImages.Png(10, 10), "three.png"),
                (SampleImages.Png(6, 9), "four.png")
            },
            "outputFormat=Webp&quality=80");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var zip = await ReadZipAsync(response);
        Assert.Equal(
            new[] { "one.webp", "two.webp", "three.webp", "four.webp" },
            zip.Entries.Select(entry => entry.Name).ToArray());
        Assert.DoesNotContain(zip.Entries, entry => entry.Name == LocalImageConverterService.ErrorsEntryName);

        await using var one = zip.GetEntry("one.webp")!.Open();
        using var image = await Image.LoadAsync(one);
        Assert.Equal(12, image.Width);
        Assert.Equal(8, image.Height);
    }

    [Fact]
    public async Task Mixed_valid_and_invalid_files_keep_successes_and_errors_txt()
    {
        await using var factory = WithParallelism(3);
        var response = await ApiClient.ConvertBatchAsync(
            factory.CreateClient(),
            new[]
            {
                (SampleImages.Png(10, 6), "photo.png"),
                ("not an image"u8.ToArray(), "notes.txt"),
                (SampleImages.Png(7, 5), "ok.png")
            },
            "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var zip = await ReadZipAsync(response);
        Assert.Equal(
            new[] { "photo.png", "ok.png", LocalImageConverterService.ErrorsEntryName },
            zip.Entries.Select(entry => entry.Name).ToArray());
        var errors = await ReadEntryAsync(zip, LocalImageConverterService.ErrorsEntryName);
        Assert.Contains("notes.txt: " + LocalImageConverterService.UnrecognizedMessage, errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("SixLabors", errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Duplicate_filenames_keep_upload_order_suffixes()
    {
        await using var factory = WithParallelism(4);
        var response = await ApiClient.ConvertBatchAsync(
            factory.CreateClient(),
            new[]
            {
                (SampleImages.Png(4, 4), "photo.png"),
                (SampleImages.Png(5, 5), "photo.png"),
                (SampleImages.Png(6, 6), "photo.png")
            },
            "outputFormat=Jpeg&quality=80");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var zip = await ReadZipAsync(response);
        Assert.Equal(
            new[] { "photo.jpg", "photo-2.jpg", "photo-3.jpg" },
            zip.Entries.Select(entry => entry.Name).ToArray());

        await using var first = zip.GetEntry("photo.jpg")!.Open();
        using var firstImage = await Image.LoadAsync(first);
        Assert.Equal(4, firstImage.Width);

        await using var second = zip.GetEntry("photo-2.jpg")!.Open();
        using var secondImage = await Image.LoadAsync(second);
        Assert.Equal(5, secondImage.Width);

        await using var third = zip.GetEntry("photo-3.jpg")!.Open();
        using var thirdImage = await Image.LoadAsync(third);
        Assert.Equal(6, thirdImage.Width);
    }

    [Fact]
    public async Task Batch_conversion_respects_the_parallelism_bound()
    {
        await using var factory = WithParallelism(2);
        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ILocalImageConverterService>();
        var probe = new ConcurrencyProbe();
        var files = Enumerable.Range(0, 4)
            .Select(i => (IFormFile)new ProbeFormFile(SampleImages.Png(8, 8), $"img-{i}.png", probe, delayMs: 150))
            .ToArray();

        var buffer = new MemoryStream();
        await service.WriteBatchAsync(
            files,
            new ImageConvertSettings { OutputFormat = ImageOutputFormat.Png },
            buffer);

        Assert.True(probe.Max >= 2, $"Expected overlapping conversions, observed {probe.Max}.");
        Assert.True(probe.Max <= 2, $"Parallelism bound was exceeded: {probe.Max}.");

        buffer.Position = 0;
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        Assert.Equal(4, zip.Entries.Count);
    }

    [Fact]
    public async Task Parallelism_of_one_converts_without_overlap()
    {
        await using var factory = WithParallelism(1);
        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ILocalImageConverterService>();
        var probe = new ConcurrencyProbe();
        var files = new IFormFile[]
        {
            new ProbeFormFile(SampleImages.Png(6, 6), "a.png", probe, delayMs: 80),
            new ProbeFormFile(SampleImages.Png(6, 6), "b.png", probe, delayMs: 80),
            new ProbeFormFile(SampleImages.Png(6, 6), "c.png", probe, delayMs: 80)
        };

        await service.WriteBatchAsync(
            files,
            new ImageConvertSettings { OutputFormat = ImageOutputFormat.Png },
            new MemoryStream());

        Assert.Equal(1, probe.Max);
    }

    [Fact]
    public void Default_batch_parallelism_is_clamped_processor_count()
    {
        var options = new ImageConversionOptions();
        Assert.Equal(0, options.BatchParallelism);
        Assert.Equal(Math.Clamp(Environment.ProcessorCount, 1, 4), options.ResolveBatchParallelism());

        options.BatchParallelism = 3;
        Assert.Equal(3, options.ResolveBatchParallelism());
    }

    private static WebApplicationFactory<Program> WithParallelism(int parallelism) =>
        new ApiFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ImageConversion:BatchParallelism", parallelism.ToString());
        });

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

    private sealed class ConcurrencyProbe
    {
        private int _current;
        private int _max;

        public int Max => _max;

        public void Enter()
        {
            var now = Interlocked.Increment(ref _current);
            int snapshot;
            do
            {
                snapshot = _max;
                if (now <= snapshot)
                    return;
            }
            while (Interlocked.CompareExchange(ref _max, now, snapshot) != snapshot);
        }

        public void Exit() => Interlocked.Decrement(ref _current);
    }

    private sealed class ProbeFormFile : IFormFile
    {
        private readonly byte[] _bytes;
        private readonly ConcurrencyProbe _probe;
        private readonly int _delayMs;

        public ProbeFormFile(byte[] bytes, string fileName, ConcurrencyProbe probe, int delayMs)
        {
            _bytes = bytes;
            FileName = fileName;
            _probe = probe;
            _delayMs = delayMs;
        }

        public string ContentType { get; set; } = "image/png";
        public string ContentDisposition { get; set; } = "";
        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
        public long Length => _bytes.Length;
        public string Name { get; set; } = "files";
        public string FileName { get; }

        public Stream OpenReadStream()
        {
            _probe.Enter();
            return new ProbeStream(new MemoryStream(_bytes, writable: false), _probe, _delayMs);
        }

        public void CopyTo(Stream target) => target.Write(_bytes, 0, _bytes.Length);

        public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default) =>
            target.WriteAsync(_bytes, cancellationToken).AsTask();
    }

    private sealed class ProbeStream : Stream
    {
        private readonly Stream _inner;
        private readonly ConcurrencyProbe _probe;
        private readonly int _delayMs;
        private bool _delayed;
        private bool _disposed;

        public ProbeStream(Stream inner, ConcurrencyProbe probe, int delayMs)
        {
            _inner = inner;
            _probe = probe;
            _delayMs = delayMs;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count)
        {
            DelayOnce().GetAwaiter().GetResult();
            return _inner.Read(buffer, offset, count);
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            await DelayOnce(cancellationToken);
            return await _inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await DelayOnce(cancellationToken);
            return await _inner.ReadAsync(buffer, cancellationToken);
        }

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (disposing)
                    _inner.Dispose();
                _probe.Exit();
            }

            base.Dispose(disposing);
        }

        private async Task DelayOnce(CancellationToken cancellationToken = default)
        {
            if (_delayed)
                return;

            _delayed = true;
            await Task.Delay(_delayMs, cancellationToken);
        }
    }
}
