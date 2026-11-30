using System.Globalization;
using Artefactus.Core;

namespace Artefactus.Desktop.Tests.Fakes;

/// <summary>
/// An in-memory store with the behaviour the desktop relies on: newest first, filters, opaque cursors, soft delete,
/// categories and the change events. Every call is recorded for the assertions.
/// </summary>
public sealed class FakeArtifactStore : IArtifactStore
{
    readonly object _gate = new();
    readonly List<ArtifactSummary> _items = [];
    readonly Dictionary<string, List<ArtifactVersionInfo>> _versions = new(StringComparer.Ordinal);
    readonly List<CategoryInfo> _categories = [];
    readonly FakeClock _clock;
    int _next = 1000;

    public FakeArtifactStore(FakeClock? clock = null, string root = @"X:\data")
    {
        _clock = clock ?? new FakeClock();
        Root = root;
    }

    public string Root { get; }

    public event EventHandler<ArtifactChange>? Changed;

    public List<ArtifactQuery> Queries { get; } = [];
    public List<string> SeenCalls { get; } = [];
    public List<UpdateArtifactRequest> Updates { get; } = [];
    public List<(string Path, CreateArtifactRequest Metadata)> Imports { get; } = [];
    public List<string> SoftDeleted { get; } = [];
    public List<string> Restored { get; } = [];
    public List<string> Purged { get; } = [];
    public List<(string Id, int Version)> DeletedVersions { get; } = [];
    public List<string> OpenedForEdit { get; } = [];
    public Exception? ImportFailure { get; set; }

    public IReadOnlyList<ArtifactSummary> Items
    {
        get
        {
            lock (_gate) return _items.ToList();
        }
    }

    public IReadOnlyList<CategoryInfo> CategoryList
    {
        get
        {
            lock (_gate) return Categories();
        }
    }

    // Seeding

    public ArtifactSummary Add(ArtifactSummary summary)
    {
        lock (_gate)
        {
            _items.RemoveAll(i => i.Id == summary.Id);
            _items.Add(summary);
            if (!_versions.ContainsKey(summary.Id))
            {
                _versions[summary.Id] = Enumerable.Range(1, Math.Max(0, summary.CurrentVersion))
                    .Select(v => new ArtifactVersionInfo(v, (summary.PublishedAt ?? summary.CreatedAt).AddHours(v - summary.CurrentVersion),
                        v == summary.CurrentVersion ? "latest" : null, summary.Author, 1000, null, true))
                    .ToList();
            }
        }

        return summary;
    }

    public CategoryInfo AddCategory(string name)
    {
        lock (_gate)
        {
            var category = new CategoryInfo("CAT" + (_next++).ToString(CultureInfo.InvariantCulture), name, _categories.Count, 0);
            _categories.Add(category);
            return category;
        }
    }

    /// <summary>An agent publishes: the summary is stored (with a new version) and the event is raised.</summary>
    public void Publish(ArtifactSummary summary)
    {
        lock (_gate) _versions.Remove(summary.Id);
        Add(summary);
        Raise(new ArtifactChange(ArtifactChangeKind.Published, summary.Id, summary.CurrentVersion));
    }

    public void Raise(ArtifactChange change) => Changed?.Invoke(this, change);

    // IArtifactStore

    public Task<CreateResult> CreateAsync(CreateArtifactRequest request, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task<PublishResult> PublishAsync(string id, string? note = null, string? author = null, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task<string> OpenForEditAsync(string id, CancellationToken ct = default)
    {
        OpenedForEdit.Add(id);
        return Task.FromResult(WorkingPath(id));
    }

    public Task<PublishResult> UpdateAsync(UpdateArtifactRequest request, CancellationToken ct = default)
    {
        Updates.Add(request);
        ArtifactSummary updated;
        lock (_gate)
        {
            var index = _items.FindIndex(i => i.Id == request.Id);
            if (index < 0) throw new InvalidOperationException("No such artifact.");
            var s = _items[index];
            string? categoryId = s.CategoryId, categoryName = s.CategoryName;
            if (request.Category is not null)
            {
                if (request.Category.Length == 0)
                {
                    categoryId = null;
                    categoryName = null;
                }
                else
                {
                    var category = _categories.FirstOrDefault(c => string.Equals(c.Name, request.Category, StringComparison.OrdinalIgnoreCase));
                    if (category is null)
                    {
                        category = new CategoryInfo("CAT" + (_next++).ToString(CultureInfo.InvariantCulture), request.Category, _categories.Count, 0);
                        _categories.Add(category);
                    }

                    categoryId = category.Id;
                    categoryName = category.Name;
                }
            }

            updated = s with
            {
                Title = request.Title is null ? s.Title : request.Title,
                Project = request.Project is null ? s.Project : request.Project.Length == 0 ? null : request.Project,
                CategoryId = categoryId,
                CategoryName = categoryName,
                Tags = request.Tags is null ? s.Tags : request.Tags.Select(t => t.Trim().ToLowerInvariant()).Distinct().ToList(),
                UpdatedAt = _clock.UtcNow,
            };
            _items[index] = updated;
        }

        Raise(new ArtifactChange(ArtifactChangeKind.MetadataChanged, request.Id));
        return Task.FromResult(new PublishResult(request.Id, updated.CurrentVersion, []));
    }

    public Task<PublishResult> ImportAsync(string sourcePath, CreateArtifactRequest metadata, CancellationToken ct = default)
    {
        if (ImportFailure is not null) throw ImportFailure;
        Imports.Add((sourcePath, metadata));
        var id = SampleData.Id(_next++);
        var summary = SampleData.Summary(id, metadata.Title, _clock, minutesAgo: 0, project: metadata.Project, source: metadata.Source,
            tags: metadata.Tags, seen: false);
        Add(summary);
        Raise(new ArtifactChange(ArtifactChangeKind.Published, id, 1));
        return Task.FromResult(new PublishResult(id, 1, []));
    }

    /// <summary>When set, a read takes its snapshot at once but completes only when the returned task does (to stage races).</summary>
    public Func<string, Task>? HoldRead { get; set; }

    public async Task<ArtifactDetails?> GetAsync(string id, CancellationToken ct = default)
    {
        ArtifactDetails? details;
        lock (_gate)
        {
            var summary = _items.FirstOrDefault(i => i.Id == id);
            details = summary is null
                ? null
                : new ArtifactDetails(summary, (_versions.GetValueOrDefault(id) ?? []).ToList(), WorkingPath(id));
        }

        if (HoldRead is { } hold) await hold(id);
        return details;
    }

    public Task<int> CountUnreadAsync(CancellationToken ct = default)
    {
        lock (_gate)
            return Task.FromResult(_items.Count(i => !i.Seen && i.State == ArtifactState.Published && i.DeletedAt is null));
    }

    public Task<ArtifactPage> ListAsync(ArtifactQuery query, CancellationToken ct = default)
    {
        Queries.Add(query);
        lock (_gate)
        {
            IEnumerable<ArtifactSummary> items = _items.Where(i => query.Deleted ? i.DeletedAt is not null : i.DeletedAt is null);
            if (query.Project is not null) items = items.Where(i => string.Equals(i.Project, query.Project, StringComparison.OrdinalIgnoreCase));
            if (query.CategoryId is not null) items = items.Where(i => i.CategoryId == query.CategoryId);
            if (query.Tag is not null) items = items.Where(i => i.Tags.Contains(query.Tag, StringComparer.OrdinalIgnoreCase));
            if (query.Text is not null)
                items = items.Where(i => (i.Title + " " + i.Description + " " + i.Project).Contains(query.Text, StringComparison.OrdinalIgnoreCase));
            var ordered = items.OrderByDescending(i => i.PublishedAt ?? i.CreatedAt).ThenByDescending(i => i.Id, StringComparer.Ordinal).ToList();
            var offset = query.Cursor is null ? 0 : int.Parse(query.Cursor, CultureInfo.InvariantCulture);
            var page = ordered.Skip(offset).Take(query.Limit).ToList();
            var next = offset + page.Count < ordered.Count ? (offset + page.Count).ToString(CultureInfo.InvariantCulture) : null;
            return Task.FromResult(new ArtifactPage(page, next));
        }
    }

    public Task<Facets> GetFacetsAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            var live = _items.Where(i => i.DeletedAt is null).ToList();
            var projects = live.Where(i => i.Project is not null).GroupBy(i => i.Project!).Select(g => new FacetCount(g.Key, g.Count()))
                .OrderByDescending(f => f.Count).ToList();
            var tags = live.SelectMany(i => i.Tags).GroupBy(t => t).Select(g => new FacetCount(g.Key, g.Count()))
                .OrderByDescending(f => f.Count).ToList();
            return Task.FromResult(new Facets(projects, Categories(), tags));
        }
    }

    public Task MarkSeenAsync(string id, CancellationToken ct = default)
    {
        SeenCalls.Add(id);
        Replace(id, s => s with { Seen = true, OpenedAt = _clock.UtcNow });
        Raise(new ArtifactChange(ArtifactChangeKind.Seen, id));
        return Task.CompletedTask;
    }

    public Task<ContentFile?> OpenContentAsync(string id, int? version, string relativePath, CancellationToken ct = default) =>
        Task.FromResult<ContentFile?>(null);

    public Task SoftDeleteAsync(string id, CancellationToken ct = default)
    {
        SoftDeleted.Add(id);
        Replace(id, s => s with { DeletedAt = _clock.UtcNow });
        Raise(new ArtifactChange(ArtifactChangeKind.Deleted, id));
        return Task.CompletedTask;
    }

    public Task RestoreAsync(string id, CancellationToken ct = default)
    {
        Restored.Add(id);
        Replace(id, s => s with { DeletedAt = null });
        Raise(new ArtifactChange(ArtifactChangeKind.Restored, id));
        return Task.CompletedTask;
    }

    public Task PurgeAsync(string id, CancellationToken ct = default)
    {
        Purged.Add(id);
        lock (_gate) _items.RemoveAll(i => i.Id == id);
        Raise(new ArtifactChange(ArtifactChangeKind.Purged, id));
        return Task.CompletedTask;
    }

    /// <summary>As the real store: the current version gives way to the newest one left; the only one cannot go.</summary>
    public Task DeleteVersionAsync(string id, int version, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var versions = _versions[id];
            var current = _items.First(i => i.Id == id).CurrentVersion;
            if (version == current)
            {
                var back = versions.Where(v => v.Version != version && v.FileAvailable).MaxBy(v => v.Version)
                    ?? throw new InvalidOperationException("The only version.");
                var index = _items.FindIndex(i => i.Id == id);
                _items[index] = _items[index] with { CurrentVersion = back.Version, PublishedAt = back.CreatedAt, UpdatedAt = _clock.UtcNow };
            }

            versions.RemoveAll(v => v.Version == version);
        }

        DeletedVersions.Add((id, version));
        Raise(new ArtifactChange(ArtifactChangeKind.VersionDeleted, id, version));
        return Task.CompletedTask;
    }

    public Task<int> DeleteOldVersionsAsync(string id, CancellationToken ct = default)
    {
        List<int> old;
        lock (_gate)
        {
            var current = _items.First(i => i.Id == id).CurrentVersion;
            old = _versions[id].Where(v => v.Version != current).Select(v => v.Version).ToList();
            _versions[id].RemoveAll(v => v.Version != current);
        }

        foreach (var version in old)
        {
            DeletedVersions.Add((id, version));
            Raise(new ArtifactChange(ArtifactChangeKind.VersionDeleted, id, version));
        }

        return Task.FromResult(old.Count);
    }

    public Task<IReadOnlyList<CategoryInfo>> GetCategoriesAsync(CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult(Categories());
    }

    public Task<CategoryInfo> CreateCategoryAsync(string name, CancellationToken ct = default)
    {
        var category = AddCategory(name);
        Raise(new ArtifactChange(ArtifactChangeKind.CategoriesChanged, null));
        return Task.FromResult(category);
    }

    public Task RenameCategoryAsync(string id, string name, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var index = _categories.FindIndex(c => c.Id == id);
            _categories[index] = _categories[index] with { Name = name };
            for (var i = 0; i < _items.Count; i++)
                if (_items[i].CategoryId == id) _items[i] = _items[i] with { CategoryName = name };
        }

        Raise(new ArtifactChange(ArtifactChangeKind.CategoriesChanged, null));
        return Task.CompletedTask;
    }

    public Task DeleteCategoryAsync(string id, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _categories.RemoveAll(c => c.Id == id);
            for (var i = 0; i < _items.Count; i++)
                if (_items[i].CategoryId == id) _items[i] = _items[i] with { CategoryId = null, CategoryName = null };
        }

        Raise(new ArtifactChange(ArtifactChangeKind.CategoriesChanged, null));
        return Task.CompletedTask;
    }

    public Task MergeCategoriesAsync(string fromId, string intoId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var into = _categories.First(c => c.Id == intoId);
            for (var i = 0; i < _items.Count; i++)
                if (_items[i].CategoryId == fromId) _items[i] = _items[i] with { CategoryId = intoId, CategoryName = into.Name };
            _categories.RemoveAll(c => c.Id == fromId);
        }

        Raise(new ArtifactChange(ArtifactChangeKind.CategoriesChanged, null));
        return Task.CompletedTask;
    }

    public string WorkingPath(string id) => Path.Combine(Root, "store", id, "current");

    IReadOnlyList<CategoryInfo> Categories() =>
        _categories.Select(c => c with { Count = _items.Count(i => i.CategoryId == c.Id && i.DeletedAt is null) }).ToList();

    void Replace(string id, Func<ArtifactSummary, ArtifactSummary> change)
    {
        lock (_gate)
        {
            var index = _items.FindIndex(i => i.Id == id);
            if (index >= 0) _items[index] = change(_items[index]);
        }
    }
}
