namespace ImageConverter.Service.Options;

/// <summary>
/// Caps for uploads and pixel buffers. Defaults are sized for ordinary photos
/// and reject decompression-bomb dimensions before ImageSharp allocates them.
/// </summary>
public sealed class ImageConversionOptions
{
    public const string SectionName = "ImageConversion";

    /// <summary>Maximum accepted upload size, in bytes. Default is 20 MiB.</summary>
    public long MaxUploadBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>Maximum width or height of a source image, in pixels.</summary>
    public int MaxSourceDimension { get; set; } = 8192;

    /// <summary>Maximum width × height of a source image.</summary>
    public long MaxSourcePixels { get; set; } = 25_000_000;

    /// <summary>Maximum width or height accepted for a resize target, in pixels.</summary>
    public int MaxResizeDimension { get; set; } = 8192;

    /// <summary>Maximum width × height of a resize target.</summary>
    public long MaxResizePixels { get; set; } = 25_000_000;

    /// <summary>Maximum number of files accepted in one batch. Default is 20.</summary>
    public int MaxBatchFiles { get; set; } = 20;

    /// <summary>Maximum total size of one batch, in bytes. Default is 100 MiB.</summary>
    public long MaxBatchBytes { get; set; } = 100L * 1024 * 1024;

    /// <summary>
    /// Concurrent conversions inside one batch. Zero uses
    /// <c>Math.Clamp(Environment.ProcessorCount, 1, 4)</c>.
    /// </summary>
    public int BatchParallelism { get; set; }

    public int ResolveBatchParallelism()
    {
        if (BatchParallelism > 0)
            return BatchParallelism;

        return Math.Clamp(Environment.ProcessorCount, 1, 4);
    }
}
