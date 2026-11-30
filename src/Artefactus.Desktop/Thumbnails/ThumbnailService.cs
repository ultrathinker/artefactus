using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>Takes a screenshot of a page into a PNG; the real one runs a hidden headless Edge.</summary>
public interface IThumbnailCapturer
{
    /// <summary>False when there is nothing to take screenshots with (no Edge); cards then keep their placeholder.</summary>
    bool IsAvailable { get; }

    /// <summary>Writes a screenshot of <paramref name="url"/> to <paramref name="outputPng"/>; false when nothing was written.</summary>
    Task<bool> CaptureAsync(Uri url, string outputPng, int virtualTimeBudgetMs, CancellationToken ct);
}

/// <summary>The picture work of the thumbnails: blank detection and scaling.</summary>
public interface IThumbnailImaging
{
    /// <summary>True for a screenshot that is (almost) one colour: the page had not drawn anything yet.</summary>
    bool IsMostlyBlank(string png);

    /// <summary>Scales (and crops to the aspect of) the screenshot into a PNG of the given size.</summary>
    void Scale(string sourcePng, string targetPng, int width, int height);
}

/// <summary>
/// The thumbnail queue: one screenshot at a time, newest requests (new versions) first, cards that are scrolled past later.
/// Each thumbnail is the 1280x800 PNG of one version (thumbs/&lt;id&gt;-vNNNN-hd.png), made once from a screenshot at
/// twice the pixel density, so it stays sharp on a wide feed and a high-DPI screen. A blank screenshot is retried
/// with a bigger time budget, then given up for this session (the card keeps its placeholder).
/// </summary>
public sealed class ThumbnailService : IThumbnailSource, IAsyncDisposable
{
    public const int Width = 1280;
    public const int Height = 800;
    public const int FirstBudgetMs = 4000;
    public const int RetryBudgetMs = 10000;
    const int MaxQueue = 400;

    /// <summary>
    /// How thumbnails look; when it changes, the ones taken before are taken again over the old files. light-1: pages are
    /// shot in the light theme, as the window shows them (they followed the dark Windows theme before).
    /// </summary>
    internal const string Look = "light-1";

    /// <summary>Thumbnails written before this moment were taken with an older look.</summary>
    readonly DateTime _takenAfter;

    readonly ArtefactusPaths _paths;
    readonly IThumbnailCapturer _capturer;
    readonly IThumbnailImaging _imaging;
    readonly Func<int> _contentPort;
    readonly object _gate = new();
    readonly LinkedList<Job> _queue = new();
    readonly HashSet<string> _known = new(StringComparer.Ordinal);
    readonly SemaphoreSlim _signal = new(0);
    readonly CancellationTokenSource _stop = new();
    Task? _worker;
    int _busy;

    public ThumbnailService(ArtefactusPaths paths, IThumbnailCapturer capturer, IThumbnailImaging imaging, Func<int> contentPort)
    {
        _paths = paths;
        _capturer = capturer;
        _imaging = imaging;
        _contentPort = contentPort;
        _takenAfter = ReadLook();
    }

    public event EventHandler<ThumbnailResult>? Completed;

    /// <summary>Screenshots taken so far (tests).</summary>
    public int Captures { get; private set; }

    public string? Existing(string id, int version)
    {
        if (version <= 0) return null;
        var path = _paths.Thumbnail(id, version);
        return IsCurrent(path) ? path : null;
    }

    public void Request(string id, int version, string entry, bool urgent)
    {
        if (version <= 0 || _stop.IsCancellationRequested) return;
        var key = Key(id, version);
        lock (_gate)
        {
            if (_known.Contains(key))
            {
                if (!urgent) return;
                var queued = _queue.First;
                while (queued is not null && queued.Value.Key != key) queued = queued.Next;
                if (queued is null) return;
                _queue.Remove(queued);
                _queue.AddFirst(queued);
                return;
            }

            _known.Add(key);
            var job = new Job(key, id, version, entry);
            if (urgent) _queue.AddFirst(job);
            else _queue.AddLast(job);
            while (_queue.Count > MaxQueue)
            {
                _known.Remove(_queue.Last!.Value.Key);
                _queue.RemoveLast();
            }
        }

        _worker ??= Task.Run(() => WorkAsync(_stop.Token));
        _signal.Release();
    }

    /// <summary>Completes when the queue is empty and no screenshot is being taken (tests).</summary>
    public async Task WhenIdleAsync(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            lock (_gate)
                if (_queue.Count == 0 && Volatile.Read(ref _busy) == 0) return;
            await Task.Delay(20).ConfigureAwait(false);
        }

        throw new TimeoutException("The thumbnail queue did not drain.");
    }

    async Task WorkAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await _signal.WaitAsync(ct).ConfigureAwait(false);
                Job? job;
                lock (_gate)
                {
                    job = _queue.First?.Value;
                    if (job is not null) _queue.RemoveFirst();
                    if (job is not null) Interlocked.Exchange(ref _busy, 1);
                }

                if (job is null) continue;
                try
                {
                    var path = await MakeAsync(job, ct).ConfigureAwait(false);
                    Completed?.Invoke(this, new ThumbnailResult(job.Id, job.Version, path));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    AppLog.Error("A thumbnail could not be made.", e);
                    Completed?.Invoke(this, new ThumbnailResult(job.Id, job.Version, null));
                }
                finally
                {
                    Interlocked.Exchange(ref _busy, 0);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }

    async Task<string?> MakeAsync(Job job, CancellationToken ct)
    {
        var target = _paths.Thumbnail(job.Id, job.Version);
        if (IsCurrent(target)) return target;
        // A thumbnail in an older look is still better than none when no new one can be taken.
        var old = File.Exists(target) ? target : null;
        if (!_capturer.IsAvailable) return old;
        return await TakeNewAsync(job, target, ct).ConfigureAwait(false) ?? old;
    }

    async Task<string?> TakeNewAsync(Job job, string target, CancellationToken ct)
    {

        var work = Path.Combine(_paths.Thumbs, ".work");
        Directory.CreateDirectory(work);
        var shot = Path.Combine(work, job.Key + "-" + Guid.NewGuid().ToString("N")[..8] + ".png");
        var scaled = shot + ".scaled.png";
        try
        {
            var url = new Uri(ContentUrls.For(job.Id, job.Version, job.Entry, _contentPort()));
            if (!await TakeAsync(url, shot, FirstBudgetMs, ct).ConfigureAwait(false)) return null;
            if (_imaging.IsMostlyBlank(shot))
            {
                DeleteWorkFile(shot);
                if (!await TakeAsync(url, shot, RetryBudgetMs, ct).ConfigureAwait(false) || _imaging.IsMostlyBlank(shot)) return null;
            }

            _imaging.Scale(shot, scaled, Width, Height);
            Directory.CreateDirectory(_paths.Thumbs);
            File.Move(scaled, target, overwrite: true);
            return target;
        }
        finally
        {
            DeleteWorkFile(shot);
            DeleteWorkFile(scaled);
        }
    }

    async Task<bool> TakeAsync(Uri url, string output, int budget, CancellationToken ct)
    {
        Captures++;
        return await _capturer.CaptureAsync(url, output, budget, ct).ConfigureAwait(false) && File.Exists(output);
    }

    /// <summary>Removes a temporary file of this service; only files under thumbs/.work are ever touched.</summary>
    void DeleteWorkFile(string path)
    {
        try
        {
            var work = Path.GetFullPath(Path.Combine(_paths.Thumbs, ".work")) + Path.DirectorySeparatorChar;
            if (!Path.GetFullPath(path).StartsWith(work, StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("A temporary thumbnail file could not be removed: " + e.Message);
        }
    }

    bool IsCurrent(string path) => File.Exists(path) && File.GetLastWriteTimeUtc(path) >= _takenAfter;

    /// <summary>
    /// The moment the current look began, kept in thumbs/look.txt. A new look (or none written yet while thumbnails exist)
    /// starts now, so every older thumbnail is taken again; an empty folder has nothing to take again.
    /// </summary>
    DateTime ReadLook()
    {
        var file = Path.Combine(_paths.Thumbs, "look.txt");
        try
        {
            if (File.Exists(file))
            {
                var parts = File.ReadAllText(file).Trim().Split(' ', 2);
                if (parts.Length == 2 && parts[0] == Look &&
                    DateTime.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var since))
                    return since.ToUniversalTime();
            }

            var hasThumbnails = Directory.Exists(_paths.Thumbs) && Directory.EnumerateFiles(_paths.Thumbs, "*.png").Any();
            var start = hasThumbnails ? DateTime.UtcNow : DateTime.MinValue;
            Directory.CreateDirectory(_paths.Thumbs);
            File.WriteAllText(file, Look + " " + start.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            if (hasThumbnails) AppLog.Info("Thumbnails are taken again in the new look (" + Look + ").");
            return start;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("The look of the thumbnails could not be read or written: " + e.Message);
            return DateTime.MinValue;
        }
    }

    static string Key(string id, int version) => id + "-v" + version.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_worker is not null)
        {
            try
            {
                await _worker.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Stopped.
            }
        }

        _stop.Dispose();
        _signal.Dispose();
    }

    sealed record Job(string Key, string Id, int Version, string Entry);
}
