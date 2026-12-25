using System.Globalization;
using ImageConverter.Model.Dtos;
using ImageConverter.Model.Enums;
using ImageConverter.Service;
using ImageConverter.Service.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ImageConverter.API.Controllers;

[Route("image-converter")]
[ApiController]
[EnableRateLimiting(StartupHelperExtension.ConvertRateLimitPolicy)]
public class ImageConverterController : ControllerBase
{
    private readonly ILocalImageConverterService _localService;
    private readonly HeavyWorkGate _gate;

    public ImageConverterController(ILocalImageConverterService localService, HeavyWorkGate gate)
    {
        _localService = localService;
        _gate = gate;
    }

    /// <summary>
    /// Converts an image to a different format locally using ImageSharp.
    /// Returns the converted file as a download.
    /// </summary>
    [HttpPost("local/convert")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> LocalConvert(
        IFormFile? file,
        [FromQuery] ImageOutputFormat outputFormat = ImageOutputFormat.Png,
        [FromQuery] int jpegQuality = 90,
        [FromQuery] int? quality = null,
        [FromQuery] bool lossless = false,
        [FromQuery] bool stripMetadata = true,
        [FromQuery] int? rotate = null,
        [FromQuery] bool flipHorizontal = false,
        [FromQuery] bool flipVertical = false,
        [FromQuery] int? cropX = null,
        [FromQuery] int? cropY = null,
        [FromQuery] int? cropWidth = null,
        [FromQuery] int? cropHeight = null,
        [FromQuery] bool favicon = false,
        [FromQuery] int? resizeWidth = null,
        [FromQuery] int? resizeHeight = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _localService.ConvertAsync(
            file,
            CreateSettings(
                outputFormat, jpegQuality, quality, lossless, stripMetadata,
                rotate, flipHorizontal, flipVertical, cropX, cropY, cropWidth, cropHeight,
                favicon, resizeWidth, resizeHeight),
            cancellationToken);

        if (result.Busy)
            return Busy();

        if (!result.Success || result.FileBytes.Length == 0)
            return BadRequest(new { error = result.ErrorMessage ?? LocalImageConverterService.FailedMessage });

        WriteSizeHeaders(Response, result);
        return File(result.FileBytes, result.ContentType, result.FileName);
    }

    /// <summary>
    /// Converts every uploaded file with the same settings and streams a zip.
    /// A file that fails is listed in errors.txt; the rest of the batch is still returned.
    /// </summary>
    [HttpPost("local/convert/batch")]
    [Consumes("multipart/form-data")]
    [ServiceFilter(typeof(BatchUploadLimitFilter))]
    [ProducesResponseType(typeof(FileResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> LocalConvertBatch(
        [FromQuery] ImageOutputFormat outputFormat = ImageOutputFormat.Png,
        [FromQuery] int jpegQuality = 90,
        [FromQuery] int? quality = null,
        [FromQuery] bool lossless = false,
        [FromQuery] bool stripMetadata = true,
        [FromQuery] int? rotate = null,
        [FromQuery] bool flipHorizontal = false,
        [FromQuery] bool flipVertical = false,
        [FromQuery] int? cropX = null,
        [FromQuery] int? cropY = null,
        [FromQuery] int? cropWidth = null,
        [FromQuery] int? cropHeight = null,
        [FromQuery] bool favicon = false,
        [FromQuery] int? resizeWidth = null,
        [FromQuery] int? resizeHeight = null,
        CancellationToken cancellationToken = default)
    {
        if (favicon)
            return BadRequest(new { error = LocalImageConverterService.FaviconBatchMessage });

        // Read the form here so an empty multipart body is "no files", not a binding error.
        var form = await Request.ReadFormAsync(cancellationToken);
        var error = _localService.ValidateBatch(form.Files);
        if (error is not null)
            return BadRequest(new { error });

        if (!_gate.TryEnterBatch())
            return Busy();

        var settings = CreateSettings(
            outputFormat, jpegQuality, quality, lossless, stripMetadata,
            rotate, flipHorizontal, flipVertical, cropX, cropY, cropWidth, cropHeight,
            favicon, resizeWidth, resizeHeight);
        var batch = form.Files;
        return new BatchZipResult(
            (stream, token) => _localService.WriteBatchAsync(batch, settings, stream, token),
            () => _gate.ExitBatch());
    }

    private IActionResult Busy()
    {
        Response.Headers.RetryAfter = _gate.BusyRetryAfterSeconds.ToString(
            System.Globalization.CultureInfo.InvariantCulture);
        return StatusCode(
            StatusCodes.Status429TooManyRequests,
            new { error = LocalImageConverterService.BusyMessage });
    }

    private static ImageConvertSettings CreateSettings(
        ImageOutputFormat outputFormat,
        int jpegQuality,
        int? quality,
        bool lossless,
        bool stripMetadata,
        int? rotate,
        bool flipHorizontal,
        bool flipVertical,
        int? cropX,
        int? cropY,
        int? cropWidth,
        int? cropHeight,
        bool favicon,
        int? resizeWidth,
        int? resizeHeight) =>
        new()
        {
            OutputFormat = outputFormat,
            JpegQuality = jpegQuality,
            Quality = quality,
            Lossless = lossless,
            StripMetadata = stripMetadata,
            Rotate = rotate,
            FlipHorizontal = flipHorizontal,
            FlipVertical = flipVertical,
            CropX = cropX,
            CropY = cropY,
            CropWidth = cropWidth,
            CropHeight = cropHeight,
            Favicon = favicon,
            ResizeWidth = resizeWidth,
            ResizeHeight = resizeHeight
        };

    internal static void WriteSizeHeaders(HttpResponse response, LocalConvertResponseDto result)
    {
        var outputBytes = result.FileBytes.Length;
        response.Headers[ImageSizeReport.OriginalBytesHeader] =
            result.OriginalBytes.ToString(CultureInfo.InvariantCulture);
        response.Headers[ImageSizeReport.OutputBytesHeader] =
            outputBytes.ToString(CultureInfo.InvariantCulture);
        response.Headers[ImageSizeReport.SizeChangePercentHeader] =
            ImageSizeReport.FormatPercent(ImageSizeReport.ChangePercent(result.OriginalBytes, outputBytes));
        response.Headers[ImageSizeReport.OutputWidthHeader] =
            result.Width.ToString(CultureInfo.InvariantCulture);
        response.Headers[ImageSizeReport.OutputHeightHeader] =
            result.Height.ToString(CultureInfo.InvariantCulture);
    }
}
