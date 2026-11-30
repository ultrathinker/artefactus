using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>
/// Runs the store's housekeeping (version retention, archiving, trash purge) once at start and then every
/// <see cref="Interval"/>, one run at a time, in the background. A failed run is written down and tried again next time.
/// </summary>
public sealed class MaintenanceScheduler : IAsyncDisposable
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromHours(6);

    readonly IStoreMaintenance _maintenance;
    readonly CancellationTokenSource _stop = new();
    Task? _loop;

    public MaintenanceScheduler(IStoreMaintenance maintenance, TimeSpan? interval = null, TimeSpan? firstDelay = null)
    {
        _maintenance = maintenance;
        Interval = interval ?? DefaultInterval;
        FirstDelay = firstDelay ?? TimeSpan.FromSeconds(20);
    }

    public TimeSpan Interval { get; }

    /// <summary>The pause after start before the first run, so the window comes up first.</summary>
    public TimeSpan FirstDelay { get; }

    public int Runs { get; private set; }

    public void Start() => _loop ??= Task.Run(() => LoopAsync(_stop.Token));

    async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(FirstDelay, ct).ConfigureAwait(false);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                try
                {
                    await _maintenance.RunOnceAsync(ct).ConfigureAwait(false);
                    Runs++;
                }
                catch (Exception e) when (e is not OperationCanceledException && e is not OutOfMemoryException)
                {
                    AppLog.Error("The housekeeping of the store failed; it runs again later.", e);
                }
            }
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null) await _loop.ConfigureAwait(false);
        _stop.Dispose();
    }
}
