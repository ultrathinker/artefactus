using System.Collections.ObjectModel;
using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>Thumbnails as the feed sees them; the real source makes them with a hidden headless Edge.</summary>
public interface IThumbnailSource
{
    /// <summary>The PNG of a version when it was already made, otherwise null.</summary>
    string? Existing(string id, int version);

    /// <summary>Queues a thumbnail; <paramref name="urgent"/> puts it before the cards that are only scrolled past.</summary>
    void Request(string id, int version, string entry, bool urgent);

    /// <summary>A thumbnail was made (Path set) or given up (Path null). Raised on any thread.</summary>
    event EventHandler<ThumbnailResult>? Completed;
}

public sealed record ThumbnailResult(string Id, int Version, string? Path);

/// <summary>
/// The feed: newest first, loaded in pages, filtered by <see cref="Filters"/>, kept live by the store's events. A new
/// artifact appears on top without moving the selection; selecting a card marks it seen.
/// </summary>
public sealed class FeedViewModel : ObservableObject, IDisposable
{
    public const int DefaultPageSize = 40;

    readonly IArtifactStore _store;
    readonly IClock _clock;
    readonly IUiDispatcher _ui;
    readonly IThumbnailSource? _thumbnails;
    readonly int _pageSize;
    readonly Dictionary<string, CardViewModel> _byId = new(StringComparer.Ordinal);
    CardViewModel? _selected;
    string? _cursor;
    bool _hasMore;
    bool _isLoading;
    bool _loaded;
    int _generation;
    int _filterVersion;
    int _unread;
    string _lastText = "";
    string? _error;
    Facets _facets = new([], [], []);
    bool _disposed;
    Task _pending = Task.CompletedTask;
    Task _changes = Task.CompletedTask;

    public FeedViewModel(IArtifactStore store, IClock clock, IUiDispatcher ui, IThumbnailSource? thumbnails = null,
        int pageSize = DefaultPageSize)
    {
        _store = store;
        _clock = clock;
        _ui = ui;
        _thumbnails = thumbnails;
        _pageSize = pageSize;
        Filters.Changed += OnFiltersChanged;
        _store.Changed += OnStoreChanged;
        if (_thumbnails is not null) _thumbnails.Completed += OnThumbnailCompleted;
    }

    public ObservableCollection<CardViewModel> Cards { get; } = [];

    public FilterState Filters { get; } = new();

    /// <summary>How long the search box waits for more typing before the feed reloads.</summary>
    public TimeSpan SearchDelay { get; set; } = TimeSpan.FromMilliseconds(250);

    public CardViewModel? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value)) return;
            _selected = value;
            Raise();
            OnSelected(value);
        }
    }

    public event EventHandler<CardViewModel?>? SelectionChanged;

    /// <summary>Raised after the feed reordered or replaced its cards, so the list can put its selection back.</summary>
    public event EventHandler? CardsReset;

    public bool HasMore
    {
        get => _hasMore;
        private set => Set(ref _hasMore, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => Set(ref _isLoading, value);
    }

    /// <summary>The store has nothing at all for the feed (no filter is active).</summary>
    public bool IsEmpty => _loaded && Cards.Count == 0 && !Filters.IsActive;

    /// <summary>The filters hide everything.</summary>
    public bool NothingMatches => _loaded && Cards.Count == 0 && Filters.IsActive;

    /// <summary>Cards among the loaded ones that were not looked at since their last publication.</summary>
    public int UnreadCount
    {
        get => _unread;
        private set => Set(ref _unread, value);
    }

    /// <summary>The last problem reading the store, for a quiet line above the feed; null when all is well.</summary>
    public string? Error
    {
        get => _error;
        private set => Set(ref _error, value);
    }

    /// <summary>The owner closed the problem line (or it closed by itself).</summary>
    public void DismissError() => Error = null;

    /// <summary>Projects, categories and tags in use, for the filter pickers.</summary>
    public Facets Facets
    {
        get => _facets;
        private set => Set(ref _facets, value);
    }

    /// <summary>The refresh started by the last filter change; tests await it.</summary>
    public Task PendingRefresh => _pending;

    public CardViewModel? Find(string id) => _byId.GetValueOrDefault(id);

    public async Task InitializeAsync()
    {
        await LoadFacetsAsync();
        await RefreshAsync();
    }

    /// <summary>Reloads the first page with the current filters; the selected card stays selected when it is still there.</summary>
    public async Task RefreshAsync()
    {
        var generation = ++_generation;
        IsLoading = true;
        ArtifactPage page;
        try
        {
            page = await _store.ListAsync(Filters.ToQuery(_pageSize, null));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (generation == _generation)
            {
                Error = Strings.StoreReadFailed(e.Message);
                IsLoading = false;
            }

            AppLog.Error("The feed could not be loaded.", e);
            return;
        }

        if (generation != _generation || _disposed) return;
        var keep = _selected;
        Cards.Clear();
        _byId.Clear();
        foreach (var summary in page.Items) AddCard(summary, Cards.Count);
        _cursor = page.NextCursor;
        HasMore = _cursor is not null;
        _loaded = true;
        Error = null;
        IsLoading = false;
        _selected = keep is null ? null : _byId.GetValueOrDefault(keep.Id);
        if (keep is not null && _selected is null)
        {
            Raise(nameof(Selected));
            SelectionChanged?.Invoke(this, null);
        }

        AfterCardsChanged();
    }

    /// <summary>Appends the next page; nothing happens while a page is loading or when there is no more.</summary>
    public async Task LoadMoreAsync()
    {
        if (!_hasMore || _isLoading || _cursor is null) return;
        var generation = _generation;
        IsLoading = true;
        ArtifactPage page;
        try
        {
            page = await _store.ListAsync(Filters.ToQuery(_pageSize, _cursor));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Error = Strings.StoreReadFailed(e.Message);
            if (generation == _generation) IsLoading = false;
            AppLog.Error("The next page of the feed could not be loaded.", e);
            return;
        }

        if (generation != _generation || _disposed) return;
        foreach (var summary in page.Items)
            if (!_byId.ContainsKey(summary.Id)) AddCard(summary, Cards.Count);
        _cursor = page.NextCursor;
        HasMore = _cursor is not null;
        IsLoading = false;
        AfterCardsChanged(reset: false);
    }

    public async Task LoadFacetsAsync()
    {
        try
        {
            Facets = await _store.GetFacetsAsync();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("The filter values could not be loaded.", e);
        }
    }

    public void SelectNewest()
    {
        if (Cards.Count > 0) Selected = Cards[0];
    }

    /// <summary>The next (older) card; at the end of the loaded cards the next page is loaded first.</summary>
    public async Task SelectNextAsync()
    {
        if (Cards.Count == 0) return;
        var index = _selected is null ? -1 : Cards.IndexOf(_selected);
        if (index + 1 >= Cards.Count && HasMore) await LoadMoreAsync();
        if (index + 1 < Cards.Count) Selected = Cards[index + 1];
    }

    /// <summary>The previous (newer) card.</summary>
    public void SelectPrevious()
    {
        if (Cards.Count == 0) return;
        var index = _selected is null ? 0 : Cards.IndexOf(_selected);
        Selected = Cards[Math.Max(0, index - 1)];
    }

    /// <summary>Makes sure one artifact is in the feed and selects it (a click on a notice). Filters that hide it are cleared.</summary>
    public async Task<CardViewModel?> RevealAsync(string id)
    {
        if (_byId.TryGetValue(id, out var present))
        {
            Selected = present;
            return present;
        }

        ArtifactDetails? details;
        try
        {
            details = await _store.GetAsync(id);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("The artifact to show could not be read.", e);
            return null;
        }

        if (details is null || details.Summary.DeletedAt is not null) return null;
        if (!Filters.Matches(details.Summary))
        {
            Filters.Clear();
            await _pending;
        }

        // Each wait above lets the feed change meanwhile: an agent that publishes and shows at once has its publication
        // applied while this read is under way, and the reload after the filters were cleared brings the card too. The
        // card that is there by now is the one to select.
        if (!_byId.TryGetValue(id, out var card))
        {
            card = InsertSorted(details.Summary);
            AfterCardsChanged();
        }

        Selected = card;
        return card;
    }

    /// <summary>Takes a card out after the owner moved it to the trash; the selection goes to its neighbour.</summary>
    public void RemoveLocally(string id) => RemoveCard(id);

    public void RefreshTimes()
    {
        foreach (var card in Cards) card.RefreshTime();
    }

    void OnSelected(CardViewModel? card)
    {
        if (card is not null && card.IsUnread)
        {
            card.MarkSeenLocally();
            RecountUnread();
            _ = MarkSeenAsync(card.Id);
        }

        SelectionChanged?.Invoke(this, card);
    }

    async Task MarkSeenAsync(string id)
    {
        try
        {
            await _store.MarkSeenAsync(id);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("The artifact could not be marked as seen.", e);
        }
    }

    void OnFiltersChanged(object? sender, EventArgs e)
    {
        var textOnly = Filters.Text != _lastText;
        _lastText = Filters.Text;
        var version = ++_filterVersion;
        _pending = RefreshAfterAsync(version, textOnly ? SearchDelay : TimeSpan.Zero);
    }

    async Task RefreshAfterAsync(int version, TimeSpan delay)
    {
        if (delay > TimeSpan.Zero) await Task.Delay(delay);
        if (version != _filterVersion || _disposed) return;
        await RefreshAsync();
    }

    void OnStoreChanged(object? sender, ArtifactChange change)
    {
        if (_disposed) return;
        // One change at a time, in the order the store raised them: a handler that read an older snapshot can never
        // finish after (and undo) the handler of a newer change.
        _ui.Post(() => _changes = ApplyInOrderAsync(_changes, change));
    }

    /// <summary>The store changes not applied yet; tests await it.</summary>
    internal Task PendingChanges => _changes;

    async Task ApplyInOrderAsync(Task previous, ArtifactChange change)
    {
        try
        {
            await previous;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("A change of the store failed.", e);
        }

        if (!_disposed) await HandleChangeAsync(change);
    }

    /// <summary>Applies one change of the store to the loaded cards. Runs on the UI thread.</summary>
    internal async Task HandleChangeAsync(ArtifactChange change)
    {
        try
        {
            switch (change.Kind)
            {
                case ArtifactChangeKind.CategoriesChanged:
                    await LoadFacetsAsync();
                    foreach (var category in Facets.Categories) Filters.RenameCategory(category.Id, category.Name);
                    if (Filters.CategoryId is { } chosen && Facets.Categories.All(c => c.Id != chosen)) Filters.SetCategory(null, null);
                    else await RefreshAsync();
                    return;
                case ArtifactChangeKind.Deleted:
                case ArtifactChangeKind.Purged:
                    if (change.Id is not null) RemoveCard(change.Id);
                    await LoadFacetsAsync();
                    return;
            }

            if (change.Id is null) return;
            var details = await _store.GetAsync(change.Id);
            if (_disposed) return;
            var summary = details?.Summary;
            if (summary is null || summary.DeletedAt is not null)
            {
                RemoveCard(change.Id);
                return;
            }

            switch (change.Kind)
            {
                case ArtifactChangeKind.DraftCreated:
                case ArtifactChangeKind.Published:
                    OnNewContent(summary, change.Kind == ArtifactChangeKind.Published);
                    await LoadFacetsAsync();
                    break;
                case ArtifactChangeKind.Restored:
                    if (!_byId.ContainsKey(summary.Id) && Filters.Matches(summary) && IsWithinLoadedRange(summary))
                    {
                        InsertSorted(summary);
                        AfterCardsChanged();
                    }

                    await LoadFacetsAsync();
                    break;
                case ArtifactChangeKind.VersionDeleted:
                    if (!_byId.TryGetValue(summary.Id, out var back) || IsStale(summary, back.Summary)) break;
                    var wentBack = summary.CurrentVersion != back.Version;
                    back.Update(summary);
                    if (wentBack && _thumbnails is not null && summary.CurrentVersion > 0)
                    {
                        // The picture of the version the artifact went back to: the stored one, or a new one.
                        back.ThumbnailPath = _thumbnails.Existing(summary.Id, summary.CurrentVersion);
                        if (back.ThumbnailPath is null) _thumbnails.Request(summary.Id, summary.CurrentVersion, summary.Entry, urgent: true);
                    }

                    // When the current version went, the artifact stands at the time of the version before it again.
                    if (MoveToItsTime(back)) AfterCardsChanged();
                    else RecountUnread();
                    break;
                default:
                    if (!_byId.TryGetValue(summary.Id, out var card) || IsStale(summary, card.Summary)) break;
                    if (!Filters.Matches(summary) && !ReferenceEquals(card, _selected))
                    {
                        RemoveCard(summary.Id);
                        break;
                    }

                    card.Update(summary);
                    RecountUnread();
                    if (change.Kind == ArtifactChangeKind.MetadataChanged) await LoadFacetsAsync();
                    break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("A change of the store could not be shown.", e);
        }
    }

    /// <summary>
    /// A new artifact or a new version: the card goes (or moves) to its place by time, which is the top for a fresh
    /// publication; the selection does not move. A card that no longer matches the filters leaves the feed unless it is the
    /// selected one.
    /// </summary>
    void OnNewContent(ArtifactSummary summary, bool published)
    {
        if (_byId.TryGetValue(summary.Id, out var card))
        {
            if (IsStale(summary, card.Summary)) return;
            if (!Filters.Matches(summary) && !ReferenceEquals(card, _selected))
            {
                RemoveCard(summary.Id);
                return;
            }

            card.Update(summary);
            if (published && MoveToItsTime(card)) AfterCardsChanged();
            else RecountUnread();
        }
        else
        {
            if (!Filters.Matches(summary)) return;
            InsertSorted(summary);
            AfterCardsChanged();
        }

        if (published && _thumbnails is not null && summary.CurrentVersion > 0)
            _thumbnails.Request(summary.Id, summary.CurrentVersion, summary.Entry, urgent: true);
    }

    /// <summary>Moves a card to the place its time gives it among the others; true when it moved.</summary>
    bool MoveToItsTime(CardViewModel card)
    {
        var from = Cards.IndexOf(card);
        var to = 0;
        foreach (var other in Cards)
            if (!ReferenceEquals(other, card) && other.SortTime > card.SortTime) to++;
        if (from < 0 || from == to) return false;
        Cards.Move(from, to);
        return true;
    }

    /// <summary>
    /// A snapshot older than what the card shows is ignored: the same version changed earlier, or a lower version that was
    /// not changed later. A lower version changed later is news: the owner deleted the current version and the artifact
    /// went back to the one before it.
    /// </summary>
    internal static bool IsStale(ArtifactSummary incoming, ArtifactSummary shown)
    {
        if (incoming.CurrentVersion > shown.CurrentVersion) return false;
        return incoming.CurrentVersion == shown.CurrentVersion
            ? incoming.UpdatedAt < shown.UpdatedAt
            : incoming.UpdatedAt <= shown.UpdatedAt;
    }

    /// <summary>A restored artifact older than everything loaded comes with a later page instead.</summary>
    bool IsWithinLoadedRange(ArtifactSummary summary)
    {
        if (!_hasMore || Cards.Count == 0) return true;
        var time = summary.PublishedAt ?? summary.CreatedAt;
        return time >= Cards[^1].SortTime;
    }

    CardViewModel InsertSorted(ArtifactSummary summary)
    {
        var time = summary.PublishedAt ?? summary.CreatedAt;
        var index = 0;
        while (index < Cards.Count && Cards[index].SortTime > time) index++;
        return AddCard(summary, index);
    }

    /// <summary>
    /// The only place a card is made. One artifact has one card: a second one would take the place of the first in the
    /// index and leave it in the feed with nothing able to update or remove it, so the card that is there is returned.
    /// </summary>
    CardViewModel AddCard(ArtifactSummary summary, int index)
    {
        if (_byId.TryGetValue(summary.Id, out var present))
        {
            AppLog.Warn($"A second card for the artifact {summary.Id} was asked for; the one in the feed is kept.");
            return present;
        }

        var card = new CardViewModel(summary, _clock);
        if (_thumbnails is not null && summary.CurrentVersion > 0)
        {
            card.ThumbnailPath = _thumbnails.Existing(summary.Id, summary.CurrentVersion);
            card.ThumbnailWanted += OnThumbnailWanted;
        }

        _byId[summary.Id] = card;
        Cards.Insert(index, card);
        return card;
    }

    void RemoveCard(string id)
    {
        if (!_byId.Remove(id, out var card)) return;
        var index = Cards.IndexOf(card);
        card.ThumbnailWanted -= OnThumbnailWanted;
        var wasSelected = ReferenceEquals(card, _selected);
        Cards.RemoveAt(index);
        if (wasSelected)
        {
            _selected = null;
            var next = Cards.Count == 0 ? null : Cards[Math.Min(index, Cards.Count - 1)];
            AfterCardsChanged();
            if (next is null)
            {
                Raise(nameof(Selected));
                SelectionChanged?.Invoke(this, null);
            }
            else
            {
                Selected = next;
            }
        }
        else
        {
            AfterCardsChanged();
        }
    }

    void AfterCardsChanged(bool reset = true)
    {
        RecountUnread();
        Raise(nameof(IsEmpty));
        Raise(nameof(NothingMatches));
        if (reset) CardsReset?.Invoke(this, EventArgs.Empty);
    }

    void RecountUnread() => UnreadCount = Cards.Count(c => c.IsUnread);

    void OnThumbnailWanted(object? sender, EventArgs e)
    {
        if (sender is CardViewModel card && _thumbnails is not null)
            _thumbnails.Request(card.Id, card.Version, card.Summary.Entry, urgent: false);
    }

    void OnThumbnailCompleted(object? sender, ThumbnailResult result) => _ui.Post(() =>
    {
        if (!_byId.TryGetValue(result.Id, out var card) || card.Version != result.Version) return;
        if (result.Path is null) card.ThumbnailFailed = true;
        else card.ThumbnailPath = result.Path;
    });

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _store.Changed -= OnStoreChanged;
        Filters.Changed -= OnFiltersChanged;
        if (_thumbnails is not null) _thumbnails.Completed -= OnThumbnailCompleted;
    }
}
