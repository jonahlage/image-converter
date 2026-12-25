using System.Buffers;
using System.IO.Compression;
using System.Text;
using ImageConverter.Model.Dtos;
using ImageConverter.Model.Enums;
using ImageConverter.Service.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Qoi;
using SixLabors.ImageSharp.Formats.Tga;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Memory;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.Processing;

namespace ImageConverter.Service.Services;

public interface ILocalImageConverterService
{
    Task<LocalConvertResponseDto> ConvertAsync(
        IFormFile? file,
        ImageConvertSettings settings,
        CancellationToken cancellationToken = default,
        bool waitForAvifSlot = false);

    string? ValidateBatch(IReadOnlyList<IFormFile>? files);

    Task WriteBatchAsync(
        IReadOnlyList<IFormFile> files,
        ImageConvertSettings settings,
        Stream destination,
        CancellationToken cancellationToken = default);
}

public class LocalImageConverterService : ILocalImageConverterService
{
    public const string NoFileMessage = "No file uploaded.";
    public const string TooLargeMessage = "The upload exceeds the maximum allowed size.";
    public const string UnrecognizedMessage = "The uploaded file is not a recognized image format.";
    public const string UndecodableMessage = "The image could not be decoded.";
    public const string DimensionsMessage = "Image dimensions exceed the maximum allowed size.";
    public const string ResizePositiveMessage = "Resize dimensions must be positive.";
    public const string ResizeTooLargeMessage = "Resize target exceeds the maximum allowed size.";
    public const string RotateMessage = "Rotate must be 90, 180, or 270.";
    public const string CropIncompleteMessage = "Crop requires x, y, width, and height.";
    public const string CropBoundsMessage = "Crop rectangle is outside the image.";
    public const string FaviconBatchMessage = "Favicon packs are created one image at a time.";
    public const string MemoryMessage = "The image exceeds the memory limit.";
    public const string FailedMessage = "Conversion failed.";
    public const string AvifEncodeTimeoutMessage = "AVIF encoding timed out.";
    public const string DecodeTimeoutMessage = "Image decoding timed out.";
    public const string BusyMessage = "The converter is busy. Try again shortly.";
    public const string RateLimitedMessage = "Too many requests. Try again later.";
    public const string NoFilesMessage = "No files uploaded.";
    public const string ErrorsEntryName = "errors.txt";

    public static string TooManyFilesMessage(int maxFiles) =>
        $"The batch exceeds the maximum of {maxFiles} files.";

    public static string BatchTooLargeMessage(long maxBytes) =>
        $"The batch exceeds the maximum allowed size of {maxBytes} bytes.";

    private readonly ILogger<LocalImageConverterService> _logger;
    private readonly ImageConversionOptions _options;
    private readonly Configuration _configuration;
    private readonly HeavyWorkGate _gate;

    public LocalImageConverterService(
        ILogger<LocalImageConverterService> logger,
        IOptions<ImageConversionOptions> options,
        Configuration configuration,
        HeavyWorkGate gate)
    {
        _logger = logger;
        _options = options.Value;
        _configuration = configuration;
        _gate = gate;
    }

    public async Task<LocalConvertResponseDto> ConvertAsync(
        IFormFile? file,
        ImageConvertSettings settings,
        CancellationToken cancellationToken = default,
        bool waitForAvifSlot = false)
    {
        if (file is null || file.Length <= 0)
            return Fail(NoFileMessage);

        if (file.Length > _options.MaxUploadBytes)
            return Fail(TooLargeMessage);

        var resizeError = ValidateRequestedResize(settings.ResizeWidth, settings.ResizeHeight);
        if (resizeError is not null)
            return Fail(resizeError);

        var avifEncode = settings.OutputFormat == ImageOutputFormat.Avif && !settings.Favicon;
        var enteredAvif = false;
        if (avifEncode)
        {
            if (waitForAvifSlot)
            {
                await _gate.EnterAvifAsync(cancellationToken);
                enteredAvif = true;
            }
            else if (!_gate.TryEnterAvif())
            {
                return Busy();
            }
            else
            {
                enteredAvif = true;
            }
        }

        try
        {
            await using var source = file.OpenReadStream();
            using var buffer = new MemoryStream();
            if (!await CopyWithinLimitAsync(source, buffer, _options.MaxUploadBytes, cancellationToken))
                return Fail(TooLargeMessage);

            buffer.Position = 0;
            var loaded = await LoadImageAsync(buffer, cancellationToken);
            if (loaded.Image is null)
                return Fail(loaded.Error ?? UnrecognizedMessage);

            using var image = loaded.Image;

            var transformError = ApplyTransforms(image, settings);
            if (transformError is not null)
                return Fail(transformError);

            if (!settings.Favicon && (settings.ResizeWidth.HasValue || settings.ResizeHeight.HasValue))
            {
                if (settings.ResizeWidth.HasValue != settings.ResizeHeight.HasValue)
                {
                    var (predictedWidth, predictedHeight) = PredictOneSided(
                        image.Width, image.Height, settings.ResizeWidth, settings.ResizeHeight);
                    if (!Fits(predictedWidth, predictedHeight, _options.MaxResizeDimension, _options.MaxResizePixels))
                        return Fail(ResizeTooLargeMessage);
                }

                image.Mutate(ctx =>
                {
                    if (settings.ResizeWidth is int width && settings.ResizeHeight is int height)
                    {
                        ctx.Resize(new ResizeOptions
                        {
                            Size = new Size(width, height),
                            Mode = ResizeMode.Max
                        });
                    }
                    else
                    {
                        ctx.Resize(settings.ResizeWidth ?? 0, settings.ResizeHeight ?? 0);
                    }
                });

                if (!Fits(image.Width, image.Height, _options.MaxResizeDimension, _options.MaxResizePixels))
                    return Fail(ResizeTooLargeMessage);
            }

            if (settings.StripMetadata)
                KeepIccOnly(image);

            if (settings.Favicon)
            {
                var zip = FaviconPack.Create(image);
                var zipName = FaviconDownloadName(file.FileName);
                _logger.LogInformation(
                    "Built a favicon pack from {InputBytes} bytes ({OutputBytes} bytes) as {FileName}",
                    buffer.Length,
                    zip.Length,
                    zipName);
                return new LocalConvertResponseDto
                {
                    Success = true,
                    FileBytes = zip,
                    ContentType = "application/zip",
                    FileName = zipName,
                    OriginalBytes = buffer.Length,
                    Width = image.Width,
                    Height = image.Height
                };
            }

            var (encoded, contentType, extension) = await EncodeAsync(image, settings, cancellationToken);
            var fileName = OutputFileName.Create(file.FileName, extension);
            var outputLength = encoded.Length;
            _logger.LogInformation(
                "Converted {InputBytes} bytes to {Format} ({OutputBytes} bytes) as {FileName}",
                buffer.Length,
                settings.OutputFormat,
                outputLength,
                fileName);

            return new LocalConvertResponseDto
            {
                Success = true,
                FileBytes = encoded,
                ContentType = contentType,
                FileName = fileName,
                OriginalBytes = buffer.Length,
                Width = image.Width,
                Height = image.Height
            };
        }
        catch (AvifConversionException ex)
        {
            _logger.LogWarning(ex.InnerException, "AVIF conversion failed ({Failure})", ex.Failure);
            return Fail(MessageFor(ex.Failure));
        }
        catch (UnknownImageFormatException)
        {
            return Fail(UnrecognizedMessage);
        }
        catch (ImageFormatException ex)
        {
            _logger.LogWarning(ex, "Rejected an image that could not be decoded");
            return Fail(UndecodableMessage);
        }
        catch (InvalidMemoryOperationException ex)
        {
            _logger.LogWarning(ex, "Rejected an image that exceeded the memory limit");
            return Fail(MemoryMessage);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Local image conversion failed");
            return Fail(FailedMessage);
        }
        finally
        {
            if (enteredAvif)
                _gate.ExitAvif();
        }
    }

    public string? ValidateBatch(IReadOnlyList<IFormFile>? files)
    {
        if (files is null || files.Count == 0)
            return NoFilesMessage;

        if (files.Count > _options.MaxBatchFiles)
            return TooManyFilesMessage(_options.MaxBatchFiles);

        long total = 0;
        foreach (var file in files)
        {
            if (file.Length > 0)
                total += file.Length;

            if (total > _options.MaxBatchBytes)
                return BatchTooLargeMessage(_options.MaxBatchBytes);
        }

        return null;
    }

    public async Task WriteBatchAsync(
        IReadOnlyList<IFormFile> files,
        ImageConvertSettings settings,
        Stream destination,
        CancellationToken cancellationToken = default)
    {
        var validationError = ValidateBatch(files);
        if (validationError is not null)
            throw new InvalidOperationException(validationError);

        var results = new LocalConvertResponseDto[files.Count];
        var parallelism = Math.Max(1, _options.ResolveBatchParallelism());
        await Parallel.ForEachAsync(
            Enumerable.Range(0, files.Count),
            new ParallelOptions
            {
                MaxDegreeOfParallelism = parallelism,
                CancellationToken = cancellationToken
            },
            async (index, token) =>
            {
                results[index] = await ConvertAsync(
                    files[index],
                    settings,
                    token,
                    waitForAvifSlot: true);
            });

        var errors = new List<string>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (var i = 0; i < files.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = files[i];
                var result = results[i];
                if (!result.Success || result.FileBytes.Length == 0)
                {
                    errors.Add($"{ErrorLabel(file.FileName)}: {result.ErrorMessage ?? FailedMessage}");
                    continue;
                }

                var entryName = UniqueEntryName(usedNames, result.FileName);
                var entry = zip.CreateEntry(entryName, CompressionLevel.NoCompression);
                await using var entryStream = entry.Open();
                await entryStream.WriteAsync(result.FileBytes, cancellationToken);
            }

            if (errors.Count > 0)
            {
                var entry = zip.CreateEntry(ErrorsEntryName, CompressionLevel.Optimal);
                await using var entryStream = entry.Open();
                var payload = Encoding.UTF8.GetBytes(string.Join('\n', errors) + "\n");
                await entryStream.WriteAsync(payload, cancellationToken);
            }
        }

        _logger.LogInformation(
            "Batch converted {FileCount} files with {FailureCount} failures",
            files.Count,
            errors.Count);
    }

    /// <summary>
    /// Auto-orient, then rotate, flip, and crop. Resize runs after this returns.
    /// </summary>
    private static string? ApplyTransforms(Image image, ImageConvertSettings settings)
    {
        image.Mutate(ctx => ctx.AutoOrient());
        if (image.Metadata.ExifProfile is { } exif)
            exif.SetValue(ExifTag.Orientation, (ushort)1);

        if (settings.Rotate is int angle && angle != 0)
        {
            var mode = angle switch
            {
                90 => RotateMode.Rotate90,
                180 => RotateMode.Rotate180,
                270 => RotateMode.Rotate270,
                _ => (RotateMode?)null
            };
            if (mode is null)
                return RotateMessage;

            image.Mutate(ctx => ctx.Rotate(mode.Value));
        }

        if (settings.FlipHorizontal)
            image.Mutate(ctx => ctx.Flip(FlipMode.Horizontal));
        if (settings.FlipVertical)
            image.Mutate(ctx => ctx.Flip(FlipMode.Vertical));

        return ApplyCrop(image, settings);
    }

    private static string? ApplyCrop(Image image, ImageConvertSettings settings)
    {
        var specified = 0;
        if (settings.CropX.HasValue) specified++;
        if (settings.CropY.HasValue) specified++;
        if (settings.CropWidth.HasValue) specified++;
        if (settings.CropHeight.HasValue) specified++;
        if (specified == 0)
            return null;
        if (specified != 4)
            return CropIncompleteMessage;

        var x = settings.CropX!.Value;
        var y = settings.CropY!.Value;
        var width = settings.CropWidth!.Value;
        var height = settings.CropHeight!.Value;
        if (x < 0 || y < 0 || width < 1 || height < 1
            || (long)x + width > image.Width
            || (long)y + height > image.Height)
            return CropBoundsMessage;

        image.Mutate(ctx => ctx.Crop(new Rectangle(x, y, width, height)));
        return null;
    }

    /// <summary>
    /// Drops EXIF, IPTC, and XMP. An ICC profile stays on the image so the encoder can write it.
    /// </summary>
    private static void KeepIccOnly(Image image)
    {
        var icc = image.Metadata.IccProfile;
        image.Metadata.ExifProfile = null;
        image.Metadata.IptcProfile = null;
        image.Metadata.XmpProfile = null;
        image.Metadata.IccProfile = icc;
        // Magick's AVIF-to-PNG handoff can store EXIF as tEXt chunks. Those are not the
        // ExifProfile, and the PNG encoder would write them back out.
        image.Metadata.GetPngMetadata().TextData = Array.Empty<SixLabors.ImageSharp.Formats.Png.Chunks.PngTextData>();
    }

    private static string FaviconDownloadName(string? uploadedFileName)
    {
        var pngName = OutputFileName.Create(uploadedFileName, ".png");
        return pngName[..^4] + "-favicon.zip";
    }

    private static string ErrorLabel(string? fileName)
    {
        var leaf = (fileName ?? string.Empty).Replace('\\', '/');
        var slash = leaf.LastIndexOf('/');
        if (slash >= 0)
            leaf = leaf[(slash + 1)..];

        var buffer = new char[Math.Min(leaf.Length, 120)];
        var length = 0;
        foreach (var c in leaf)
        {
            if (length == buffer.Length)
                break;
            if (c is '\r' or '\n' or '\0')
                continue;
            buffer[length++] = c;
        }

        var cleaned = new string(buffer, 0, length).Trim();
        return cleaned.Length == 0 ? "upload" : cleaned;
    }

    private static string UniqueEntryName(HashSet<string> used, string fileName)
    {
        if (used.Add(fileName))
            return fileName;

        var extension = Path.GetExtension(fileName);
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        for (var i = 2; ; i++)
        {
            var candidate = $"{baseName}-{i}{extension}";
            if (used.Add(candidate))
                return candidate;
        }
    }

    private string? ValidateRequestedResize(int? resizeWidth, int? resizeHeight)
    {
        if (resizeWidth is < 1 || resizeHeight is < 1)
            return ResizePositiveMessage;

        if (resizeWidth is int width && width > _options.MaxResizeDimension)
            return ResizeTooLargeMessage;

        if (resizeHeight is int height && height > _options.MaxResizeDimension)
            return ResizeTooLargeMessage;

        if (resizeWidth is int boxWidth && resizeHeight is int boxHeight
            && (long)boxWidth * boxHeight > _options.MaxResizePixels)
            return ResizeTooLargeMessage;

        return null;
    }

    private static (int Width, int Height) PredictOneSided(
        int sourceWidth, int sourceHeight, int? resizeWidth, int? resizeHeight)
    {
        if (resizeWidth is int width)
        {
            var height = Math.Max(1, (int)Math.Round(sourceHeight * (width / (double)sourceWidth)));
            return (width, height);
        }

        var onlyHeight = resizeHeight!.Value;
        var predictedWidth = Math.Max(1, (int)Math.Round(sourceWidth * (onlyHeight / (double)sourceHeight)));
        return (predictedWidth, onlyHeight);
    }

    private static bool Fits(int width, int height, int maxDimension, long maxPixels) =>
        width > 0
        && height > 0
        && width <= maxDimension
        && height <= maxDimension
        && (long)width * height <= maxPixels;

    private static async Task<bool> CopyWithinLimitAsync(
        Stream source, Stream destination, long maxBytes, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(81_920);
        try
        {
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
            {
                total += read;
                if (total > maxBytes)
                    return false;

                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private readonly record struct LoadedSource(Image? Image, string? Error);

    /// <summary>
    /// AVIF and HEIC/HEIF are identified from the <c>ftyp</c> brand and decoded with Magick.NET.
    /// Every other upload stays on ImageSharp.
    /// </summary>
    private async Task<LoadedSource> LoadImageAsync(MemoryStream buffer, CancellationToken cancellationToken)
    {
        if (TryCopyAvif(buffer, out var avifPayload))
            return await DecodeMagickAsync(avifPayload, heic: false, cancellationToken);

        if (TryCopyHeif(buffer, out var heifPayload))
            return await DecodeMagickAsync(heifPayload, heic: true, cancellationToken);

        buffer.Position = 0;
        var identifyOptions = new DecoderOptions
        {
            Configuration = _configuration,
            MaxFrames = 1,
            SkipMetadata = true
        };

        var info = await Image.IdentifyAsync(identifyOptions, buffer, cancellationToken);
        if (info is null)
            return new LoadedSource(null, UnrecognizedMessage);

        if (info.Width <= 0 || info.Height <= 0)
            return new LoadedSource(null, UndecodableMessage);

        if (!Fits(info.Width, info.Height, _options.MaxSourceDimension, _options.MaxSourcePixels))
            return new LoadedSource(null, DimensionsMessage);

        buffer.Position = 0;
        var options = new DecoderOptions
        {
            Configuration = _configuration,
            MaxFrames = 1,
            SkipMetadata = false
        };
        return new LoadedSource(await Image.LoadAsync(options, buffer, cancellationToken), null);
    }

    private async Task<(byte[] Bytes, string ContentType, string Extension)> EncodeAsync(
        Image image,
        ImageConvertSettings settings,
        CancellationToken cancellationToken)
    {
        if (settings.OutputFormat != ImageOutputFormat.Avif)
        {
            var (encoder, contentType, extension) = GetEncoder(settings);
            using var output = new MemoryStream();
            await image.SaveAsync(output, encoder, cancellationToken);
            return (output.ToArray(), contentType, extension);
        }

        var encoded = await AvifMagickBridge.EncodeAsync(
            image,
            settings.ResolveAvifQuality(),
            settings.Lossless,
            cancellationToken);
        return (encoded, "image/avif", ".avif");
    }

    private static string MessageFor(AvifFailure failure) => failure switch
    {
        AvifFailure.Undecodable => UndecodableMessage,
        AvifFailure.Dimensions => DimensionsMessage,
        AvifFailure.Memory => MemoryMessage,
        AvifFailure.Timeout => AvifEncodeTimeoutMessage,
        AvifFailure.DecodeTimeout => DecodeTimeoutMessage,
        _ => FailedMessage
    };

    private async Task<LoadedSource> DecodeMagickAsync(
        byte[] payload,
        bool heic,
        CancellationToken cancellationToken)
    {
        var label = heic ? "HEIC" : "AVIF";
        try
        {
            var (width, height) = AvifMagickBridge.ReadDimensions(payload);
            if (width <= 0 || height <= 0)
                return new LoadedSource(null, UndecodableMessage);

            if (!Fits(width, height, _options.MaxSourceDimension, _options.MaxSourcePixels))
                return new LoadedSource(null, DimensionsMessage);

            var loadOptions = new DecoderOptions
            {
                Configuration = _configuration,
                MaxFrames = 1,
                SkipMetadata = false
            };
            var decoded = heic
                ? await AvifMagickBridge.DecodeHeicAsync(payload, loadOptions, cancellationToken)
                : await AvifMagickBridge.DecodeAsync(payload, loadOptions, cancellationToken);
            return new LoadedSource(decoded, null);
        }
        catch (AvifConversionException ex)
        {
            _logger.LogWarning(ex.InnerException, "{Format} decoding failed ({Failure})", label, ex.Failure);
            return new LoadedSource(null, MessageFor(ex.Failure));
        }
    }

    private static bool TryCopyAvif(MemoryStream buffer, out byte[] payload)
    {
        payload = Array.Empty<byte>();
        if (buffer.Length > int.MaxValue || !buffer.TryGetBuffer(out var segment))
            return false;

        var written = segment.AsSpan(0, (int)buffer.Length);
        if (!AvifDetector.IsAvif(written))
            return false;

        payload = written.ToArray();
        return true;
    }

    private static bool TryCopyHeif(MemoryStream buffer, out byte[] payload)
    {
        payload = Array.Empty<byte>();
        if (buffer.Length > int.MaxValue || !buffer.TryGetBuffer(out var segment))
            return false;

        var written = segment.AsSpan(0, (int)buffer.Length);
        if (!HeifDetector.IsHeif(written))
            return false;

        payload = written.ToArray();
        return true;
    }

    private static LocalConvertResponseDto Fail(string message) =>
        new()
        {
            Success = false,
            ErrorMessage = message
        };

    private static LocalConvertResponseDto Busy() =>
        new()
        {
            Success = false,
            Busy = true,
            ErrorMessage = BusyMessage
        };

    private static (IImageEncoder encoder, string contentType, string extension) GetEncoder(
        ImageConvertSettings settings)
    {
        return settings.OutputFormat switch
        {
            ImageOutputFormat.Png => (new PngEncoder(), "image/png", ".png"),
            ImageOutputFormat.Jpeg => (new JpegEncoder { Quality = settings.ResolveJpegQuality() },
                "image/jpeg", ".jpg"),
            ImageOutputFormat.Webp => (CreateWebpEncoder(settings), "image/webp", ".webp"),
            ImageOutputFormat.Bmp => (new BmpEncoder(), "image/bmp", ".bmp"),
            ImageOutputFormat.Tiff => (new TiffEncoder(), "image/tiff", ".tiff"),
            ImageOutputFormat.Gif => (new GifEncoder(), "image/gif", ".gif"),
            ImageOutputFormat.Tga => (new TgaEncoder(), "image/tga", ".tga"),
            ImageOutputFormat.Qoi => (new QoiEncoder(), "image/qoi", ".qoi"),
            _ => throw new ArgumentOutOfRangeException(
                nameof(settings), settings.OutputFormat, "Unsupported output format.")
        };
    }

    /// <summary>
    /// Omitting both <c>quality</c> and <c>lossless</c> keeps <see cref="WebpEncoder"/> defaults,
    /// which is what older clients already received. An explicit quality forces a lossy encode
    /// so the value is applied even when the image has an alpha channel.
    /// </summary>
    private static WebpEncoder CreateWebpEncoder(ImageConvertSettings settings)
    {
        if (!settings.Lossless && settings.Quality is null)
            return new WebpEncoder();

        if (settings.Quality is null)
            return new WebpEncoder { FileFormat = WebpFileFormatType.Lossless };

        return new WebpEncoder
        {
            Quality = settings.ResolveWebpQuality(),
            FileFormat = settings.Lossless ? WebpFileFormatType.Lossless : WebpFileFormatType.Lossy
        };
    }
}
