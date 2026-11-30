using Artefactus.Core;

namespace Artefactus.Desktop;

public enum FilterKind
{
    Project,
    Category,
    Tag,
}

/// <summary>An active filter shown as a removable chip above the feed.</summary>
public sealed record FilterChip(FilterKind Kind, string Label);

/// <summary>
/// The quiet filters of the feed: a search text and at most one project, one category and one tag. Every change raises
/// <see cref="Changed"/> once; the feed reloads on it.
/// </summary>
public sealed class FilterState : ObservableObject
{
    string? _project;
    string? _categoryId;
    string? _categoryName;
    string? _tag;
    string _text = "";
    IReadOnlyList<FilterChip> _chips = [];

    public event EventHandler? Changed;

    public string? Project => _project;

    public string? CategoryId => _categoryId;

    public string? CategoryName => _categoryName;

    public string? Tag => _tag;

    public string Text => _text;

    public IReadOnlyList<FilterChip> Chips => _chips;

    /// <summary>A project, a category or a tag is chosen (the search text is not counted).</summary>
    public bool HasPickers => _project is not null || _categoryId is not null || _tag is not null;

    public bool IsActive => HasPickers || _text.Length > 0;

    public void SetProject(string? project) => Apply(() => _project = Normalize(project));

    public void SetCategory(string? id, string? name) => Apply(() =>
    {
        _categoryId = string.IsNullOrEmpty(id) ? null : id;
        _categoryName = _categoryId is null ? null : name ?? id;
    });

    public void SetTag(string? tag) => Apply(() => _tag = Normalize(tag)?.ToLowerInvariant());

    public void SetText(string? text) => Apply(() => _text = text?.Trim() ?? "");

    public void Remove(FilterChip chip)
    {
        switch (chip.Kind)
        {
            case FilterKind.Project:
                SetProject(null);
                break;
            case FilterKind.Category:
                SetCategory(null, null);
                break;
            case FilterKind.Tag:
                SetTag(null);
                break;
        }
    }

    /// <summary>Clears every filter and the search text. Returns false when there was nothing to clear.</summary>
    public bool Clear()
    {
        if (!IsActive) return false;
        Apply(() =>
        {
            _project = null;
            _categoryId = null;
            _categoryName = null;
            _tag = null;
            _text = "";
        });
        return true;
    }

    /// <summary>A category was renamed: the chip follows without reloading the feed.</summary>
    public void RenameCategory(string id, string name)
    {
        if (_categoryId != id || _categoryName == name) return;
        _categoryName = name;
        RebuildChips();
    }

    public ArtifactQuery ToQuery(int limit, string? cursor) =>
        new(_project, _categoryId, _tag, _text.Length == 0 ? null : _text, Deleted: false, Limit: limit, Cursor: cursor);

    /// <summary>Whether an artifact belongs in the feed under these filters (used for live inserts).</summary>
    public bool Matches(ArtifactSummary summary)
    {
        if (summary.DeletedAt is not null) return false;
        if (_project is not null && !string.Equals(summary.Project, _project, StringComparison.OrdinalIgnoreCase)) return false;
        if (_categoryId is not null && summary.CategoryId != _categoryId) return false;
        if (_tag is not null && !summary.Tags.Any(t => string.Equals(t, _tag, StringComparison.OrdinalIgnoreCase))) return false;
        if (_text.Length > 0)
        {
            var hit = Contains(summary.Title, _text) || Contains(summary.Description, _text) || Contains(summary.Project, _text);
            if (!hit) return false;
        }

        return true;
    }

    static bool Contains(string? value, string text) => value is not null && value.Contains(text, StringComparison.OrdinalIgnoreCase);

    static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    void Apply(Action change)
    {
        var before = (_project, _categoryId, _tag, _text);
        change();
        if (before == (_project, _categoryId, _tag, _text)) return;
        RebuildChips();
        Raise(nameof(Project));
        Raise(nameof(CategoryId));
        Raise(nameof(Tag));
        Raise(nameof(Text));
        Raise(nameof(IsActive));
        Raise(nameof(HasPickers));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    void RebuildChips()
    {
        var chips = new List<FilterChip>(3);
        if (_project is not null) chips.Add(new FilterChip(FilterKind.Project, _project));
        if (_categoryId is not null) chips.Add(new FilterChip(FilterKind.Category, _categoryName ?? _categoryId));
        if (_tag is not null) chips.Add(new FilterChip(FilterKind.Tag, "#" + _tag));
        _chips = chips;
        Raise(nameof(Chips));
    }
}
