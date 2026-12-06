using ImageConverter.Service;
using ImageConverter.Service.Options;
using ImageConverter.Service.Services;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ImageConverter.API;

public static class StartupHelperExtension
{
    public const string GitHubPagesOrigin = "https://jonahlage.github.io";
    public const string InvalidRequestMessage = "The request is invalid.";
    public const string UnexpectedErrorMessage = "An unexpected error occurred.";

    public static void ConfigureServices(this WebApplicationBuilder builder)
    {
        var limits = builder.Configuration.GetSection(ImageConversionOptions.SectionName).Get<ImageConversionOptions>()
            ?? new ImageConversionOptions();
        EnsurePositive(limits);

        var listenUrl = ListenAddress.FromPort(Environment.GetEnvironmentVariable("PORT"));
        if (listenUrl is not null)
            builder.WebHost.UseUrls(listenUrl);

        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = limits.MaxUploadBytes;
        });

        builder.Services.Configure<FormOptions>(options =>
        {
            options.MultipartBodyLengthLimit = limits.MaxUploadBytes;
            options.MultipartHeadersLengthLimit = 16 * 1024;
        });

        var allowedOrigins = ResolveAllowedOrigins(
            builder.Environment.IsDevelopment(),
            builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>(),
            builder.Configuration["ALLOWED_ORIGINS"]);
        builder.Services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
            {
                policy.WithOrigins(allowedOrigins)
                    .WithMethods(HttpMethods.Get, HttpMethods.Post, HttpMethods.Options)
                    .AllowAnyHeader()
                    .WithExposedHeaders(
                        ImageSizeReport.OriginalBytesHeader,
                        ImageSizeReport.OutputBytesHeader,
                        ImageSizeReport.SizeChangePercentHeader,
                        ImageSizeReport.OutputWidthHeader,
                        ImageSizeReport.OutputHeightHeader,
                        "Content-Disposition");
            });
        });

        builder.Services.AddControllers();
        builder.Services.Configure<ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory = _ =>
                new BadRequestObjectResult(new { error = InvalidRequestMessage });
        });

        builder.Services.Configure<ImageConversionOptions>(
            builder.Configuration.GetSection(ImageConversionOptions.SectionName));
        AvifMagickBridge.ApplyResourceLimits(limits);
        builder.Services.AddSingleton(sp =>
            ImageSharpConfigurationFactory.Create(
                sp.GetRequiredService<IOptions<ImageConversionOptions>>().Value));
        builder.Services.AddScoped<ILocalImageConverterService, LocalImageConverterService>();
        builder.Services.AddScoped<BatchUploadLimitFilter>();
    }

    public static WebApplication ConfigurePipeline(this WebApplication app)
    {
        var listenUrl = ListenAddress.FromPort(Environment.GetEnvironmentVariable("PORT"));
        if (listenUrl is null)
        {
            app.Logger.LogInformation(
                "PORT is not set. Local development listens on http://localhost:5000.");
        }
        else
        {
            app.Logger.LogInformation("Listening on {ListenUrl} from PORT.", listenUrl);
        }

        // CORS wraps the exception handler so error responses still carry
        // Access-Control-Allow-Origin for the GitHub Pages frontend.
        app.UseCors();
        app.UseExceptionHandler(handler =>
        {
            handler.Run(async context =>
            {
                var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
                if (exception is OperationCanceledException || context.RequestAborted.IsCancellationRequested)
                    return;

                var logger = context.RequestServices
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger("ImageConverter.API");
                logger.LogError(exception, "Unhandled request exception");

                var tooLarge = exception is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge }
                    || (exception is InvalidDataException
                        && exception.Message.Contains("length", StringComparison.OrdinalIgnoreCase));

                context.Response.StatusCode = tooLarge
                    ? StatusCodes.Status413PayloadTooLarge
                    : StatusCodes.Status500InternalServerError;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = tooLarge
                        ? LocalImageConverterService.TooLargeMessage
                        : UnexpectedErrorMessage
                });
            });
        });

        app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
        app.MapControllers();
        return app;
    }

    private static void EnsurePositive(ImageConversionOptions limits)
    {
        if (limits.MaxUploadBytes <= 0
            || limits.MaxSourceDimension <= 0
            || limits.MaxSourcePixels <= 0
            || limits.MaxResizeDimension <= 0
            || limits.MaxResizePixels <= 0
            || limits.MaxBatchFiles <= 0
            || limits.MaxBatchBytes <= 0)
        {
            throw new InvalidOperationException("ImageConversion limits must all be positive.");
        }
    }

    public static string[] ResolveAllowedOrigins(
        bool isDevelopment,
        IEnumerable<string> configuredOrigins,
        string? allowedOriginsVariable)
    {
        var origins = new HashSet<string>(StringComparer.Ordinal)
        {
            GitHubPagesOrigin
        };
        var ignoredWildcard = false;

        void AddMany(IEnumerable<string> values)
        {
            foreach (var value in values)
            {
                if (string.IsNullOrWhiteSpace(value))
                    continue;

                foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (part == "*")
                    {
                        ignoredWildcard = true;
                        continue;
                    }

                    origins.Add(part.TrimEnd('/'));
                }
            }
        }

        AddMany(configuredOrigins);
        if (!string.IsNullOrWhiteSpace(allowedOriginsVariable))
            AddMany(new[] { allowedOriginsVariable });

        if (isDevelopment)
        {
            origins.Add("http://localhost:3000");
            origins.Add("http://127.0.0.1:3000");
            origins.Add("http://localhost:5000");
            origins.Add("http://127.0.0.1:5000");
        }

        if (ignoredWildcard)
        {
            Console.WriteLine(
                "Warning: CORS origin '*' is ignored. Set explicit origins in ALLOWED_ORIGINS.");
        }

        var list = origins.ToArray();
        Console.WriteLine("CORS allowed origins: " + string.Join(", ", list));
        return list;
    }
}
