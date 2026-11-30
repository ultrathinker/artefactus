using Artefactus.Core;

namespace Artefactus.Desktop;

public enum MainMode
{
    /// <summary>The feed on the left, the selected artifact on the right.</summary>
    Feed,

    /// <summary>The styles gallery on the left, the selected template on the right.</summary>
    Styles,
}

/// <summary>
/// The main window as a model: the feed, the viewer of the selected artifact and the styles gallery, plus the actions that
/// span them (keyboard moves, a click on a notice, a drop of files, the trash).
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    readonly IArtifactStore _store;
    readonly IUiDispatcher _ui;
    MainMode _mode;
    bool _filtersOpen;
    string? _notice;
    bool _disposed;
    Task _viewerLoad = Task.CompletedTask;

    public MainViewModel(IArtifactStore store, ISettingsStore settings, IStyleRegistry styles, IClock clock, IUiDispatcher ui,
        IBrowserLauncher browser, IClipboardService clipboard, IShellService shell, IConfirmer confirmer,
        IThumbnailSource? thumbnails = null, int pageSize = FeedViewModel.DefaultPageSize)
    {
        _store = store;
        _ui = ui;
        Settings = settings;
        Feed = new FeedViewModel(store, clock, ui, thumbnails, pageSize);
        Viewer = new ViewerViewModel(store, settings, clock, browser, clipboard, shell, confirmer);
        Gallery = new StylesGalleryViewModel(styles, settings);
        Feed.SelectionChanged += OnSelectionChanged;
        _store.Changed += OnStoreChanged;
    }

    public ISettingsStore Settings { get; }

    public FeedViewModel Feed { get; }

    public ViewerViewModel Viewer { get; }

    public StylesGalleryViewModel Gallery { get; }

    public MainMode Mode
    {
        get => _mode;
        set
        {
            if (!Set(ref _mode, value)) return;
            if (value == MainMode.Styles) Gallery.Reload();
        }
    }

    /// <summary>The row with the Project, Category and Tag pickers is open.</summary>
    public bool FiltersOpen
    {
        get => _filtersOpen;
        set => Set(ref _filtersOpen, value);
    }

    /// <summary>A short line about the last import, or null.</summary>
    public string? Notice
    {
        get => _notice;
        set => Set(ref _notice, value);
    }

    /// <summary>The viewer load started by the last selection; tests await it.</summary>
    public Task ViewerLoad => _viewerLoad;

    public Task InitializeAsync() => Feed.InitializeAsync();

    /// <summary>Brings one artifact up in the feed and the viewer (a click on a notice, a second start).</summary>
    public async Task ShowArtifactAsync(string id)
    {
        Mode = MainMode.Feed;
        await Feed.RevealAsync(id);
        await _viewerLoad;
    }

    public void ToggleStyles() => Mode = Mode == MainMode.Styles ? MainMode.Feed : MainMode.Styles;

    public Task SelectNextAsync() => Mode == MainMode.Feed ? Feed.SelectNextAsync() : Task.CompletedTask;

    public void SelectPrevious()
    {
        if (Mode == MainMode.Feed) Feed.SelectPrevious();
    }

    public void SelectNewest()
    {
        if (Mode == MainMode.Feed) Feed.SelectNewest();
    }

    /// <summary>Esc: the filters and the search go away. Returns false when nothing was active.</summary>
    public bool ClearFilters()
    {
        var cleared = Feed.Filters.Clear();
        if (cleared) FiltersOpen = false;
        return cleared;
    }

    /// <summary>Delete: asks, then moves the selected artifact to the trash; the selection moves to the next card.</summary>
    public async Task TrashSelectedAsync()
    {
        if (Mode != MainMode.Feed || Feed.Selected is null || Viewer.CurrentId != Feed.Selected.Id) return;
        var id = Feed.Selected.Id;
        if (await Viewer.TrashAsync()) Feed.RemoveLocally(id);
    }

    /// <summary>Copies dropped files and folders into the store (only .html/.htm files and folders) and shows the newest.</summary>
    public async Task<IReadOnlyList<string>> ImportAsync(IEnumerable<string> paths, ArtifactSource source = ArtifactSource.Drop)
    {
        var items = ImportPlanner.Plan(paths, out var rejected);
        var imported = new List<string>();
        var failed = new List<string>();
        foreach (var item in items)
        {
            try
            {
                var result = await _store.ImportAsync(item.Path, new CreateArtifactRequest(item.Title, Source: source));
                imported.Add(result.Id);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                failed.Add(Path.GetFileName(item.Path) + ": " + e.Message);
                AppLog.Error("A dropped item could not be imported.", e);
            }
        }

        Notice = Strings.ImportSummary(imported.Count, rejected.Select(Path.GetFileName).ToList()!, failed);
        if (imported.Count > 0) await ShowArtifactAsync(imported[^1]);
        return imported;
    }

    void OnSelectionChanged(object? sender, CardViewModel? card)
    {
        _viewerLoad = Viewer.ShowAsync(card?.Id);
    }

    void OnStoreChanged(object? sender, ArtifactChange change)
    {
        if (_disposed || change.Id is null && change.Kind != ArtifactChangeKind.CategoriesChanged) return;
        _ui.Post(() =>
        {
            if (_disposed) return;
            if (change.Kind == ArtifactChangeKind.CategoriesChanged)
            {
                _ = Viewer.RefreshAsync(newVersion: false);
                return;
            }

            if (change.Id != Viewer.CurrentId) return;
            switch (change.Kind)
            {
                case ArtifactChangeKind.WorkingFilesChanged:
                    Viewer.OnWorkingFilesChanged();
                    break;
                case ArtifactChangeKind.Published:
                    _ = Viewer.RefreshAsync(newVersion: true);
                    break;
                case ArtifactChangeKind.VersionDeleted:
                    // The current version went: the artifact is back at an older one, and the live page shows it.
                    _ = Viewer.RefreshAsync(newVersion: change.Version == Viewer.Details?.Summary.CurrentVersion);
                    break;
                case ArtifactChangeKind.MetadataChanged:
                case ArtifactChangeKind.Archived:
                case ArtifactChangeKind.Unarchived:
                    _ = Viewer.RefreshAsync(newVersion: false);
                    break;
            }
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _store.Changed -= OnStoreChanged;
        Feed.SelectionChanged -= OnSelectionChanged;
        Feed.Dispose();
    }
}
