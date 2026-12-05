using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.Metadata.Profiles.Icc;
using SixLabors.ImageSharp.Metadata.Profiles.Iptc;
using SixLabors.ImageSharp.Metadata.Profiles.Xmp;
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

    public static readonly Rgba32 Mark = new(255, 0, 0, 255);
    public static readonly Rgba32 Background = new(10, 20, 30, 255);

    public static byte[] MarkedPng(int width, int height, int markX, int markY)
    {
        using var image = new Image<Rgba32>(width, height, Background);
        image[markX, markY] = Mark;
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// 20×10 PNG whose EXIF orientation is 6 (rotate 90° clockwise for display).
    /// The red pixel is stored at (0, 0).
    /// </summary>
    public static byte[] OrientedPng()
    {
        using var image = new Image<Rgba32>(20, 10, Background);
        image[0, 0] = Mark;
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Orientation, (ushort)6);
        exif.SetValue(ExifTag.Software, SecretSoftware);
        image.Metadata.ExifProfile = exif;
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    public const string SecretSoftware = "secret-software";
    public const string SecretCaption = "secret-caption";
    public const string SecretTitle = "secret-title";

    /// <summary>
    /// JPEG carrying EXIF GPS, IPTC, XMP, and an ICC profile.
    /// </summary>
    public static byte[] TaggedJpeg(out byte[] iccBytes)
    {
        iccBytes = MinimalIcc();
        using var image = new Image<Rgba32>(16, 12, new Rgba32(20, 140, 90, 255));
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Software, SecretSoftware);
        exif.SetValue(ExifTag.GPSLatitudeRef, "N");
        exif.SetValue(ExifTag.GPSLatitude, new[]
        {
            new Rational(47, 1),
            new Rational(37, 1),
            new Rational(0, 1)
        });
        image.Metadata.ExifProfile = exif;

        var iptc = new IptcProfile();
        iptc.SetValue(IptcTag.Caption, SecretCaption, strict: false);
        image.Metadata.IptcProfile = iptc;

        var xmp = "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>" +
                  "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">" +
                  "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
                  "<rdf:Description xmlns:dc=\"http://purl.org/dc/elements/1.1/\">" +
                  "<dc:title>" + SecretTitle + "</dc:title>" +
                  "</rdf:Description></rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>";
        image.Metadata.XmpProfile = new XmpProfile(Encoding.UTF8.GetBytes(xmp));
        image.Metadata.IccProfile = new IccProfile(iccBytes);

        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream, new JpegEncoder { Quality = 90 });
        return stream.ToArray();
    }

    /// <summary>
    /// A small ICC profile ImageSharp accepts as metadata: a display RGB header plus one
    /// in-range tag. It is not a full color transform. The test checks that these bytes survive.
    /// </summary>
    private static byte[] MinimalIcc()
    {
        const int length = 152;
        var data = new byte[length];
        data[2] = (byte)(length >> 8);
        data[3] = (byte)length;
        data[8] = 2;
        data[9] = 0x20;
        "mntr"u8.CopyTo(data.AsSpan(12));
        "RGB "u8.CopyTo(data.AsSpan(16));
        "XYZ "u8.CopyTo(data.AsSpan(20));
        data[24] = 0x07;
        data[25] = 0xE6;
        "acsp"u8.CopyTo(data.AsSpan(36));
        data[131] = 1;
        "desc"u8.CopyTo(data.AsSpan(132));
        data[139] = 144;
        data[143] = 8;
        "text"u8.CopyTo(data.AsSpan(144));
        return data;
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
