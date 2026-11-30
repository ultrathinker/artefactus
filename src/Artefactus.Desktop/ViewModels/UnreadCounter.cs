using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>
/// The real number of unread artifacts for the tray dot and tooltip: asked from the store at start and again shortly after
/// every change that can move it (a burst of changes makes one query). It does not depend on how much of the feed is loaded
/// or on the filters.
/// </summary>
public sealed class UnreadCounter : ObservableObject, IDisposable
{
    readonly IArtifactStore _store;
    readonly IUiDispatcher _ui;
    int _count;
    int _generation;
    bool _disposed;

    public UnreadCounter(IArtifactStore store, IUiDispatcher ui)
    {
        _store = store;
        _ui = ui;
        _store.Changed += OnChanged;
    }

    /// <summary>How long a change waits for the next one before the store is asked.</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(300);

    public int Count
    {
        get => _count;
        private set => Set(ref _count, value);
    }

    /// <summary>The last scheduled recount; tests await it.</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    public async Task RefreshAsync()
    {
        int count;
        try
        {
            count = await _store.CountUnreadAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("The unread artifacts could not be counted.", e);
            return;
        }

        _ui.Post(() =>
        {
            if (!_disposed) Count = count;
        });
    }

    void OnChanged(object? sender, ArtifactChange change)
    {
        if (_disposed) return;
        switch (change.Kind)
        {
            case ArtifactChangeKind.Published:
            case ArtifactChangeKind.Seen:
            case ArtifactChangeKind.Deleted:
            case ArtifactChangeKind.Restored:
            case ArtifactChangeKind.Purged:
                var generation = Interlocked.Increment(ref _generation);
                Pending = RecountLaterAsync(generation);
                break;
        }
    }

    async Task RecountLaterAsync(int generation)
    {
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay).ConfigureAwait(false);
        if (generation != Volatile.Read(ref _generation) || _disposed) return;
        await RefreshAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _store.Changed -= OnChanged;
    }
}
