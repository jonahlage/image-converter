using System.Globalization;

namespace ImageConverter.Service;

/// <summary>
/// Byte-size comparison exposed as response headers. The body stays the converted file.
/// </summary>
public static class ImageSizeReport
{
    public const string OriginalBytesHeader = "X-Original-Bytes";
    public const string OutputBytesHeader = "X-Output-Bytes";
    public const string SizeChangePercentHeader = "X-Size-Change-Percent";
    public const string OutputWidthHeader = "X-Output-Width";
    public const string OutputHeightHeader = "X-Output-Height";

    public static decimal ChangePercent(long originalBytes, long outputBytes)
    {
        if (originalBytes <= 0)
            return 0m;

        return Math.Round(
            (outputBytes - originalBytes) * 100m / originalBytes,
            1,
            MidpointRounding.AwayFromZero);
    }

    public static string FormatPercent(decimal percent) =>
        percent.ToString("0.0", CultureInfo.InvariantCulture);
}
