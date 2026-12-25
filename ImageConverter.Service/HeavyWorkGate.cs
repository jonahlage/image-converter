using ImageConverter.Service.Options;
using Microsoft.Extensions.Options;

namespace ImageConverter.Service;

/// <summary>
/// Caps concurrent AVIF encodes and batch zip jobs so a burst cannot saturate
/// the Railway container. Callers that cannot enter immediately are rejected.
/// </summary>
public sealed class HeavyWorkGate : IDisposable
{
    private readonly SemaphoreSlim _avif;
    private readonly SemaphoreSlim _batch;

    public HeavyWorkGate(IOptions<RateLimitingOptions> options)
    {
        var value = options.Value;
        _avif = new SemaphoreSlim(value.AvifConcurrency, value.AvifConcurrency);
        _batch = new SemaphoreSlim(value.BatchConcurrency, value.BatchConcurrency);
        BusyRetryAfterSeconds = value.BusyRetryAfterSeconds;
        AvifConcurrency = value.AvifConcurrency;
        BatchConcurrency = value.BatchConcurrency;
    }

    public int AvifConcurrency { get; }

    public int BatchConcurrency { get; }

    public int BusyRetryAfterSeconds { get; }

    public bool TryEnterAvif() => _avif.Wait(0);

    public Task EnterAvifAsync(CancellationToken cancellationToken) =>
        _avif.WaitAsync(cancellationToken);

    public void ExitAvif() => _avif.Release();

    public bool TryEnterBatch() => _batch.Wait(0);

    public void ExitBatch() => _batch.Release();

    public void Dispose()
    {
        _avif.Dispose();
        _batch.Dispose();
    }
}
