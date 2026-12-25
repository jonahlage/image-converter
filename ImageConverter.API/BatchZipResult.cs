using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace ImageConverter.API;

/// <summary>
/// Writes a zip straight to the response body so the batch does not hold every
/// converted image at once.
/// </summary>
public sealed class BatchZipResult : IActionResult
{
    public const string ContentTypeValue = "application/zip";
    public const string DownloadName = "converted.zip";

    private readonly Func<Stream, CancellationToken, Task> _write;
    private readonly Action? _onCompleted;

    public BatchZipResult(Func<Stream, CancellationToken, Task> write, Action? onCompleted = null)
    {
        _write = write;
        _onCompleted = onCompleted;
    }

    public async Task ExecuteResultAsync(ActionContext context)
    {
        try
        {
            var response = context.HttpContext.Response;
            // ZipArchive writes the central directory with a synchronous Write.
            // Entry bytes are still written asynchronously, one image at a time.
            var bodyControl = context.HttpContext.Features.Get<IHttpBodyControlFeature>();
            if (bodyControl is not null)
                bodyControl.AllowSynchronousIO = true;

            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = ContentTypeValue;
            var disposition = new ContentDispositionHeaderValue("attachment")
            {
                FileName = DownloadName,
                FileNameStar = DownloadName
            };
            response.Headers.ContentDisposition = disposition.ToString();
            await _write(response.Body, context.HttpContext.RequestAborted);
        }
        finally
        {
            _onCompleted?.Invoke();
        }
    }
}
