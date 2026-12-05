using System.Globalization;
using ImageConverter.Model.Dtos;
using ImageConverter.Model.Enums;
using ImageConverter.Service;
using ImageConverter.Service.Services;
using Microsoft.AspNetCore.Mvc;

namespace ImageConverter.API.Controllers;

[Route("image-converter")]
[ApiController]
public class ImageConverterController : ControllerBase
{
    private readonly ILocalImageConverterService _localService;

    public ImageConverterController(ILocalImageConverterService localService)
    {
        _localService = localService;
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
        [FromQuery] int? resizeWidth = null,
        [FromQuery] int? resizeHeight = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _localService.ConvertAsync(
            file,
            new ImageConvertSettings
            {
                OutputFormat = outputFormat,
                JpegQuality = jpegQuality,
                Quality = quality,
                Lossless = lossless,
                ResizeWidth = resizeWidth,
                ResizeHeight = resizeHeight
            },
            cancellationToken);

        if (!result.Success || result.FileBytes.Length == 0)
            return BadRequest(new { error = result.ErrorMessage ?? LocalImageConverterService.FailedMessage });

        WriteSizeHeaders(Response, result);
        return File(result.FileBytes, result.ContentType, result.FileName);
    }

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
