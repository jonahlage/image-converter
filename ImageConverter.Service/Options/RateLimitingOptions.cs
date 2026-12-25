namespace ImageConverter.Service.Options;

/// <summary>
/// Per-IP request limits and CPU-heavy conversion slots. Defaults fit one
/// Railway Pro instance that also serves the GitHub Pages demo.
/// </summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Accepted convert/batch/favicon requests per client IP in one window.</summary>
    public int PermitLimit { get; set; } = 30;

    /// <summary>Fixed-window length, in seconds.</summary>
    public int WindowSeconds { get; set; } = 60;

    /// <summary>Queued requests per IP after the permit limit. Zero rejects immediately.</summary>
    public int QueueLimit { get; set; } = 0;

    /// <summary>Concurrent AVIF encodes allowed in this process.</summary>
    public int AvifConcurrency { get; set; } = 2;

    /// <summary>Concurrent batch zip conversions allowed in this process.</summary>
    public int BatchConcurrency { get; set; } = 2;

    /// <summary>Retry-After value, in seconds, when a concurrency slot is unavailable.</summary>
    public int BusyRetryAfterSeconds { get; set; } = 2;
}
