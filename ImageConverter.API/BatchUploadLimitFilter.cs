using ImageConverter.Service.Options;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace ImageConverter.API;

/// <summary>
/// The single-image endpoint keeps the per-file body cap. A batch is allowed to
/// grow to <see cref="ImageConversionOptions.MaxBatchBytes"/> instead.
/// </summary>
public sealed class BatchUploadLimitFilter : IResourceFilter
{
    private readonly IOptions<ImageConversionOptions> _options;

    public BatchUploadLimitFilter(IOptions<ImageConversionOptions> options)
    {
        _options = options;
    }

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var limit = _options.Value.MaxBatchBytes;
        var feature = context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
            feature.MaxRequestBodySize = limit;

        // Replace the form feature before model binding reads the multipart body.
        // The global form cap stays at the single-image limit.
        context.HttpContext.Features.Set<IFormFeature>(new FormFeature(
            context.HttpContext.Request,
            new FormOptions
            {
                MultipartBodyLengthLimit = limit,
                MultipartHeadersLengthLimit = 16 * 1024
            }));
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
