using System.IO.Compression;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace ImageConverter.Service;

/// <summary>
/// Builds a favicon zip. ImageSharp 3.2.1 has no ICO encoder, so favicon.ico is a
/// PNG-compressed icon container around images produced by <see cref="ImageExtensions.SaveAsPng"/>.
/// </summary>
public static class FaviconPack
{
    public const string IcoName = "favicon.ico";
    public const string AppleTouchName = "apple-touch-icon.png";
    public const string Icon192Name = "icon-192.png";
    public const string Icon512Name = "icon-512.png";

    public static byte[] Create(Image image)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var ico = BuildIco(new (int Size, byte[] Png)[]
            {
                (16, RenderSquarePng(image, 16)),
                (32, RenderSquarePng(image, 32)),
                (48, RenderSquarePng(image, 48))
            });
            Write(zip, IcoName, ico);
            Write(zip, AppleTouchName, RenderSquarePng(image, 180));
            Write(zip, Icon192Name, RenderSquarePng(image, 192));
            Write(zip, Icon512Name, RenderSquarePng(image, 512));
        }

        return output.ToArray();
    }

    public static byte[] BuildIco(IReadOnlyList<(int Size, byte[] Png)> images)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)images.Count);
        var offset = 6 + (16 * images.Count);
        foreach (var (size, png) in images)
        {
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(png.Length);
            writer.Write(offset);
            offset += png.Length;
        }

        foreach (var (_, png) in images)
            writer.Write(png);

        writer.Flush();
        return stream.ToArray();
    }

    private static byte[] RenderSquarePng(Image source, int size)
    {
        using var square = source.Clone(ctx => ctx.Resize(new ResizeOptions
        {
            Size = new Size(size, size),
            Mode = ResizeMode.Crop,
            Position = AnchorPositionMode.Center
        }));
        using var stream = new MemoryStream();
        square.SaveAsPng(stream);
        return stream.ToArray();
    }

    private static void Write(ZipArchive zip, string name, byte[] bytes)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
        using var entryStream = entry.Open();
        entryStream.Write(bytes);
    }
}
