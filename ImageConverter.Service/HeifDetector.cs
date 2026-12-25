namespace ImageConverter.Service;

/// <summary>
/// Detects a HEIC/HEIF file from its ISO BMFF <c>ftyp</c> box.
/// Brands <c>heic</c>, <c>heix</c>, <c>hevc</c>, <c>hevx</c>, <c>mif1</c>, and <c>msf1</c>
/// count. AVIF is excluded even when it also lists the generic <c>mif1</c> brand.
/// </summary>
internal static class HeifDetector
{
    public static bool IsHeif(ReadOnlySpan<byte> data) =>
        !AvifDetector.IsAvif(data) && IsoBmff.HasAnyBrand(data, IsHeifBrand);

    private static bool IsHeifBrand(ReadOnlySpan<byte> brand) =>
        brand.SequenceEqual("heic"u8)
        || brand.SequenceEqual("heix"u8)
        || brand.SequenceEqual("hevc"u8)
        || brand.SequenceEqual("hevx"u8)
        || brand.SequenceEqual("mif1"u8)
        || brand.SequenceEqual("msf1"u8);
}
