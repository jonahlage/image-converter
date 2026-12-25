namespace ImageConverter.API;

/// <summary>
/// Standard browser security headers for every API response, including
/// health checks, CORS preflight, errors, and binary downloads.
/// </summary>
public static class SecurityHeaders
{
    public const string ContentTypeOptions = "nosniff";
    public const string ReferrerPolicy = "no-referrer";
    public const string FrameOptions = "DENY";
    public const string PermissionsPolicy =
        "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(static state =>
            {
                Apply((HttpResponse)state!);
                return Task.CompletedTask;
            }, context.Response);

            await next();
        });

    internal static void Apply(HttpResponse response)
    {
        var headers = response.Headers;
        headers["X-Content-Type-Options"] = ContentTypeOptions;
        headers["Referrer-Policy"] = ReferrerPolicy;
        headers["X-Frame-Options"] = FrameOptions;
        headers["Permissions-Policy"] = PermissionsPolicy;
    }
}
