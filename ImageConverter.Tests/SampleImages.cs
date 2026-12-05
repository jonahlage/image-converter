using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace ImageConverter.Tests;

internal static class SampleImages
{
    public static byte[] Png(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(30, 90, 200, 255));
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// Opaque noise. Flat colors barely change size across JPEG/WebP quality settings.
    /// The seed keeps the bytes stable from run to run.
    /// </summary>
    public static byte[] NoisyPng(int width, int height, int seed = 1)
    {
        using var image = new Image<Rgba32>(width, height);
        var random = new Random(seed);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                image[x, y] = new Rgba32(
                    (byte)random.Next(256),
                    (byte)random.Next(256),
                    (byte)random.Next(256),
                    255);
            }
        }

        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// A tiny PNG whose IHDR claims a huge pixel buffer and whose payload is not a real bitmap.
    /// </summary>
    public static byte[] PngHeader(uint width, uint height)
    {
        var data = new byte[13];
        WriteUInt32(data, 0, width);
        WriteUInt32(data, 4, height);
        data[8] = 8;
        data[9] = 2;
        var chunk = new byte[4 + data.Length];
        "IHDR"u8.CopyTo(chunk);
        data.CopyTo(chunk.AsSpan(4));
        var crc = Crc32(chunk);

        using var stream = new MemoryStream();
        stream.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        WriteUInt32(stream, 13);
        stream.Write(chunk);
        WriteUInt32(stream, crc);
        return stream.ToArray();
    }

    private static void WriteUInt32(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        buffer[0] = (byte)(value >> 24);
        buffer[1] = (byte)(value >> 16);
        buffer[2] = (byte)(value >> 8);
        buffer[3] = (byte)value;
        stream.Write(buffer);
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFF_FFFF;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB8_8320 : crc >> 1;
        }

        return ~crc;
    }
}
