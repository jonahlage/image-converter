namespace ImageConverter.Service;

/// <summary>
/// Detects an AVIF file from its ISO BMFF <c>ftyp</c> box.
/// Brands <c>avif</c>, <c>avis</c>, and <c>avio</c> count, whether they are the major
/// brand or a compatible brand. HEIC brands are not AVIF.
/// </summary>
internal static class AvifDetector
{
    public static bool IsAvif(ReadOnlySpan<byte> data) =>
        IsoBmff.HasAnyBrand(data, IsAvifBrand);

    private static bool IsAvifBrand(ReadOnlySpan<byte> brand) =>
        brand.SequenceEqual("avif"u8)
        || brand.SequenceEqual("avis"u8)
        || brand.SequenceEqual("avio"u8);
}
