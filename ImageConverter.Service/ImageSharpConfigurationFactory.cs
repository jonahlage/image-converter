using ImageConverter.Service.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Memory;

namespace ImageConverter.Service;

public static class ImageSharpConfigurationFactory
{
    /// <summary>
    /// Clones the default ImageSharp configuration and caps a single buffer allocation
    /// so a decoded image cannot request multiple gigabytes.
    /// </summary>
    public static Configuration Create(ImageConversionOptions options)
    {
        var pixels = Math.Max(options.MaxSourcePixels, options.MaxResizePixels);
        var budgetBytes = pixels * 8L; // RGBA plus one working buffer
        var megabytes = (int)Math.Clamp(budgetBytes / (1024 * 1024), 64L, 1024L);

        var configuration = Configuration.Default.Clone();
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions
        {
            AllocationLimitMegabytes = megabytes
        });
        return configuration;
    }
}
