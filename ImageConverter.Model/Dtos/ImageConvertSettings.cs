using ImageConverter.Model.Enums;

namespace ImageConverter.Model.Dtos;

/// <summary>
/// Options for one conversion. New members stay optional so an old
/// <c>outputFormat</c> / <c>jpegQuality</c> / resize call keeps its previous behavior.
/// </summary>
public sealed class ImageConvertSettings
{
    public ImageOutputFormat OutputFormat { get; init; } = ImageOutputFormat.Png;

    /// <summary>
    /// JPEG quality used when <see cref="Quality"/> is omitted. Clamped to 1–100.
    /// The historical default is 90.
    /// </summary>
    public int JpegQuality { get; init; } = 90;

    /// <summary>
    /// Quality for JPEG, WebP, and AVIF, 1–100. When set, it overrides <see cref="JpegQuality"/>
    /// for JPEG and sets the WebP or AVIF encoder quality. Values outside 1–100 are clamped.
    /// AVIF does not use <see cref="JpegQuality"/> when this is omitted.
    /// </summary>
    public int? Quality { get; init; }

    /// <summary>
    /// Encodes WebP or AVIF losslessly. Ignored for every other format. When false and
    /// <see cref="Quality"/> is omitted, WebP keeps the previous encoder defaults.
    /// AVIF uses quality 85 in that case, or quality 100 and 4:4:4 chroma when this is true.
    /// </summary>
    public bool Lossless { get; init; }

    /// <summary>
    /// Removes EXIF (including GPS), IPTC, and XMP before encoding. The ICC color
    /// profile is kept. Defaults to true, including when the query parameter is omitted.
    /// </summary>
    public bool StripMetadata { get; init; } = true;

    public int? ResizeWidth { get; init; }

    public int? ResizeHeight { get; init; }

    /// <summary>Clockwise degrees after auto-orient. Null or 0 leaves the image unrotated. Allowed: 90, 180, 270.</summary>
    public int? Rotate { get; init; }

    public bool FlipHorizontal { get; init; }

    public bool FlipVertical { get; init; }

    public int? CropX { get; init; }

    public int? CropY { get; init; }

    public int? CropWidth { get; init; }

    public int? CropHeight { get; init; }

    /// <summary>
    /// Returns a zip of favicon images instead of a single encoded file.
    /// Resize is ignored; the pack uses fixed sizes.
    /// </summary>
    public bool Favicon { get; init; }

    public int ResolveJpegQuality() => Math.Clamp(Quality ?? JpegQuality, 1, 100);

    public int ResolveWebpQuality() => Math.Clamp(Quality ?? 75, 1, 100);

    /// <summary>AVIF quality, 1–100. Omitted <see cref="Quality"/> defaults to 85, not <see cref="JpegQuality"/>.</summary>
    public int ResolveAvifQuality() => Math.Clamp(Quality ?? 85, 1, 100);
}
