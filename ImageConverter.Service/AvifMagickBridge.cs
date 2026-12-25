using ImageConverter.Service.Options;
using ImageMagick;
using ImageMagick.Formats;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Png;
using SharpXmp = SixLabors.ImageSharp.Metadata.Profiles.Xmp;

namespace ImageConverter.Service;

internal enum AvifFailure
{
    Undecodable,
    Dimensions,
    Memory,
    Timeout,
    DecodeTimeout,
    Failed
}

internal sealed class AvifConversionException : Exception
{
    public AvifConversionException(AvifFailure failure, Exception? inner = null)
        : base(failure.ToString(), inner)
    {
        Failure = failure;
    }

    public AvifFailure Failure { get; }
}

/// <summary>
/// Magick.NET reads AVIF and HEIC/HEIF and writes AVIF. Pixels still move through ImageSharp
/// so resize, crop, and metadata stripping stay on the existing path.
/// </summary>
internal static class AvifMagickBridge
{
    public const int EncodeSpeed = 6;
    public static readonly TimeSpan EncodeTimeout = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan DecodeTimeout = TimeSpan.FromSeconds(60);

    private static readonly PngEncoder HandoffEncoder = new()
    {
        CompressionLevel = PngCompressionLevel.BestSpeed,
        ColorType = PngColorType.RgbWithAlpha
    };

    public static void ApplyResourceLimits(ImageConversionOptions options)
    {
        var dimension = (ulong)Math.Max(options.MaxSourceDimension, options.MaxResizeDimension);
        var pixels = (ulong)Math.Max(options.MaxSourcePixels, options.MaxResizePixels);
        ResourceLimits.Width = dimension;
        ResourceLimits.Height = dimension;
        ResourceLimits.Area = pixels;

        var budget = MemoryBudgetBytes(pixels);
        ResourceLimits.Memory = budget;
        ResourceLimits.Disk = budget;
    }

    /// <summary>
    /// Same byte budget <see cref="ImageSharpConfigurationFactory"/> uses for one image:
    /// width × height × 8, clamped to 64–1024 MiB.
    /// </summary>
    public static ulong MemoryBudgetBytes(ulong pixels)
    {
        var budgetBytes = pixels * 8UL;
        var megabytes = (ulong)Math.Clamp(budgetBytes / (1024UL * 1024UL), 64UL, 1024UL);
        return megabytes * 1024UL * 1024UL;
    }

    public static (int Width, int Height) ReadDimensions(ReadOnlySpan<byte> data)
    {
        try
        {
            var info = new MagickImageInfo(data);
            if (info.Width > int.MaxValue || info.Height > int.MaxValue)
                throw new AvifConversionException(AvifFailure.Dimensions);

            return (checked((int)info.Width), checked((int)info.Height));
        }
        catch (MagickResourceLimitErrorException ex)
        {
            throw new AvifConversionException(AvifFailure.Dimensions, ex);
        }
        catch (MagickException ex)
        {
            throw new AvifConversionException(AvifFailure.Undecodable, ex);
        }
    }

    public static Task<Image> DecodeAsync(
        ReadOnlyMemory<byte> data,
        DecoderOptions loadOptions,
        CancellationToken cancellationToken) =>
        DecodeAsync(data, loadOptions, cancellationToken, preserveOrientation: true, autoOrientHeic: false);

    /// <summary>
    /// HEIC/HEIF decode. Magick's <c>heic:preserve-orientation</c> flag, which AVIF needs,
    /// reports the wrong pixel size for HEVC stills, so this path lets Magick apply
    /// orientation and then clears the EXIF tag so ImageSharp does not rotate again.
    /// </summary>
    public static Task<Image> DecodeHeicAsync(
        ReadOnlyMemory<byte> data,
        DecoderOptions loadOptions,
        CancellationToken cancellationToken) =>
        DecodeAsync(data, loadOptions, cancellationToken, preserveOrientation: false, autoOrientHeic: true);

    private static async Task<Image> DecodeAsync(
        ReadOnlyMemory<byte> data,
        DecoderOptions loadOptions,
        CancellationToken cancellationToken,
        bool preserveOrientation,
        bool autoOrientHeic)
    {
        var settings = new MagickReadSettings();
        settings.SetDefines(new HeicReadDefines
        {
            PrimaryImage = true,
            PreserveOrientation = preserveOrientation
        });

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(DecodeTimeout);
        using var image = new MagickImage();
        try
        {
            using var input = new MemoryStream(data.ToArray(), writable: false);
            await image.ReadAsync(input, settings, timeoutCts.Token);

            if (autoOrientHeic)
                NormalizeHeicOrientation(image);

            var xmp = image.GetXmpProfile()?.ToByteArray();
            using var png = new MemoryStream();
            await image.WriteAsync(png, MagickFormat.Png32, timeoutCts.Token);
            png.Position = 0;

            var decoded = await Image.LoadAsync(loadOptions, png, timeoutCts.Token);
            if (xmp is { Length: > 0 })
                decoded.Metadata.XmpProfile = new SharpXmp.XmpProfile(xmp);
            return decoded;
        }
        catch (MagickResourceLimitErrorException ex)
        {
            throw new AvifConversionException(AvifFailure.Memory, ex);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new AvifConversionException(AvifFailure.DecodeTimeout, ex);
        }
        catch (MagickException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (MagickException) when (timeoutCts.IsCancellationRequested)
        {
            throw new AvifConversionException(AvifFailure.DecodeTimeout);
        }
        catch (MagickException ex)
        {
            throw new AvifConversionException(AvifFailure.Undecodable, ex);
        }
    }

    /// <summary>
    /// Magick applies HEIC orientation while decoding but can leave the EXIF tag at
    /// the original value. ImageSharp would then rotate a second time.
    /// </summary>
    private static void NormalizeHeicOrientation(MagickImage image)
    {
        image.AutoOrient();
        var exif = image.GetExifProfile();
        if (exif is null)
            return;

        exif.SetValue(ExifTag.Orientation, (ushort)1);
        image.SetProfile(exif);
    }

    public static async Task<byte[]> EncodeAsync(
        Image image,
        int quality,
        bool lossless,
        CancellationToken cancellationToken)
    {
        using var png = new MemoryStream();
        await image.SaveAsync(png, HandoffEncoder, cancellationToken);
        var pngBytes = png.ToArray();
        var profiles = ProfileBytes.Capture(image);

        var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(EncodeTimeout);
        var encodeTask = Task.Run(
            () => WriteAvif(pngBytes, profiles, quality, lossless, timeoutCts.Token),
            CancellationToken.None);
        _ = encodeTask.ContinueWith(
            _ => timeoutCts.Dispose(),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        try
        {
            return await WaitAsync(encodeTask, timeoutCts.Token, cancellationToken);
        }
        catch (AvifConversionException)
        {
            throw;
        }
        catch (MagickResourceLimitErrorException ex)
        {
            throw new AvifConversionException(AvifFailure.Memory, ex);
        }
        catch (MagickException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (MagickException ex)
        {
            throw new AvifConversionException(AvifFailure.Failed, ex);
        }
    }

    /// <summary>
    /// Waits for an encode and turns a timeout into <see cref="AvifConversionException"/>
    /// with <see cref="AvifFailure.Timeout"/>. A cancelled request token is rethrown.
    /// </summary>
    internal static async Task<T> WaitAsync<T>(
        Task<T> encode,
        CancellationToken timeoutToken,
        CancellationToken requestToken)
    {
        try
        {
            return await encode.WaitAsync(timeoutToken);
        }
        catch (OperationCanceledException) when (requestToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (encode.IsCompletedSuccessfully)
        {
            return await encode;
        }
        catch (OperationCanceledException ex)
        {
            Observe(encode);
            throw new AvifConversionException(AvifFailure.Timeout, ex);
        }
    }

    private static byte[] WriteAvif(
        byte[] png,
        ProfileBytes profiles,
        int quality,
        bool lossless,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var image = new MagickImage(png);
        profiles.Apply(image);
        image.Quality = (uint)(lossless ? 100 : quality);

        var defines = new HeicWriteDefines
        {
            Speed = EncodeSpeed
        };
        if (lossless)
            defines.Chroma = HeicChroma.Chroma444;
        image.Settings.SetDefines(defines);
        image.Progress += (_, args) =>
        {
            if (cancellationToken.IsCancellationRequested)
                args.Cancel = true;
        };

        using var output = new MemoryStream();
        try
        {
            image.Write(output, MagickFormat.Avif);
        }
        catch (MagickException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        return output.ToArray();
    }

    private static void Observe(Task task)
    {
        _ = task.ContinueWith(
            completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private readonly record struct ProfileBytes(byte[]? Icc, byte[]? Exif, byte[]? Xmp)
    {
        public static ProfileBytes Capture(Image image) => new(
            image.Metadata.IccProfile?.ToByteArray(),
            image.Metadata.ExifProfile?.ToByteArray(),
            image.Metadata.XmpProfile?.ToByteArray());

        public void Apply(MagickImage image)
        {
            SetOrRemove(image, "icc", Icc is null ? null : new ColorProfile(Icc));
            SetOrRemove(image, "exif", Exif is null ? null : new ExifProfile(Exif));
            SetOrRemove(image, "xmp", Xmp is null ? null : new XmpProfile(Xmp));
        }

        private static void SetOrRemove(MagickImage image, string name, IImageProfile? profile)
        {
            if (profile is null)
            {
                if (image.ProfileNames.Contains(name))
                    image.RemoveProfile(name);
                return;
            }

            image.SetProfile(profile);
        }
    }
}
