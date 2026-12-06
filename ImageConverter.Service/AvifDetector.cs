namespace ImageConverter.Service;

/// <summary>
/// Detects an AVIF file from its ISO BMFF <c>ftyp</c> box.
/// Brands <c>avif</c>, <c>avis</c>, and <c>avio</c> count, whether they are the major
/// brand or a compatible brand. Other <c>ftyp</c> brands, including HEIC, do not.
/// </summary>
internal static class AvifDetector
{
    public static bool IsAvif(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12 || !data.Slice(4, 4).SequenceEqual("ftyp"u8))
            return false;

        var boxSize = ReadUInt32BigEndian(data);
        int brandAt;
        int end;
        if (boxSize == 1)
        {
            if (data.Length < 20)
                return false;

            brandAt = 16;
            var large = ReadUInt64BigEndian(data.Slice(8, 8));
            end = large == 0 || large > (ulong)data.Length ? data.Length : (int)large;
        }
        else if (boxSize == 0)
        {
            brandAt = 8;
            end = data.Length;
        }
        else
        {
            brandAt = 8;
            end = boxSize > (uint)data.Length ? data.Length : (int)boxSize;
        }

        if (brandAt + 4 > data.Length || brandAt + 4 > end)
            return false;

        if (IsAvifBrand(data.Slice(brandAt, 4)))
            return true;

        for (var offset = brandAt + 8; offset + 4 <= end && offset + 4 <= data.Length; offset += 4)
        {
            if (IsAvifBrand(data.Slice(offset, 4)))
                return true;
        }

        return false;
    }

    private static bool IsAvifBrand(ReadOnlySpan<byte> brand) =>
        brand.SequenceEqual("avif"u8)
        || brand.SequenceEqual("avis"u8)
        || brand.SequenceEqual("avio"u8);

    private static uint ReadUInt32BigEndian(ReadOnlySpan<byte> data) =>
        ((uint)data[0] << 24) | ((uint)data[1] << 16) | ((uint)data[2] << 8) | data[3];

    private static ulong ReadUInt64BigEndian(ReadOnlySpan<byte> data)
    {
        ulong value = 0;
        for (var i = 0; i < 8; i++)
            value = (value << 8) | data[i];
        return value;
    }
}
