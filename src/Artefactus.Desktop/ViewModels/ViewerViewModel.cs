using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>One entry of the version picker. <see cref="Version"/> null is the working folder (the live current version).</summary>
public sealed record VersionChoice(int? Version, string Label, bool Available)
{
    public override string ToString() => Label;
}

/// <summary>
/// The right side of the window for one artifact: the header (title, chips, author, versions, actions) and the address the
/// web view shows. Edits go to the store; the store's events bring the new state back.
/// </summary>
public sealed class ViewerViewModel : ObservableObject
{
    readonly IArtifactStore _store;
    readonly ISettingsStore _settings;
    readonly IClock _clock;
    readonly IBrowserLauncher _browser;
    readonly IClipboardService _clipboard;
    readonly IShellService _shell;
    readonly IConfirmer _confirmer;
    ArtifactDetails? _details;
    IReadOnlyList<VersionChoice> _versions = [];
    VersionChoice? _selectedVersion;
    Uri? _url;
    string? _blockedUrl;
    string? _status;
    int _loadGeneration;
    int _reloadGeneration;

    public ViewerViewModel(IArtifactStore store, ISettingsStore settings, IClock clock, IBrowserLauncher browser,
        IClipboardService clipboard, IShellService shell, IConfirmer confirmer)
    {
        _store = store;
        _settings = settings;
        _clock = clock;
        _browser = browser;
        _clipboard = clipboard;
        _shell = shell;
        _confirmer = confirmer;
    }

    /// <summary>How long the live view waits for an agent to finish writing before it reloads.</summary>
    public TimeSpan ReloadDelay { get; set; } = TimeSpan.FromMilliseconds(400);

    public ArtifactDetails? Details => _details;

    public string? CurrentId => _details?.Summary.Id;

    public bool HasArtifact => _details is not null;

    public string Title => _details is null ? "" :
        string.IsNullOrWhiteSpace(_details.Summary.Title) ? Strings.Untitled : _details.Summary.Title;

    public string? Project => _details?.Summary.Project;

    public string? CategoryId => _details?.Summary.CategoryId;

    public string? CategoryName => _details?.Summary.CategoryName;

    public IReadOnlyList<string> Tags => _details?.Summary.Tags ?? [];

    public bool IsDraft => _details?.Summary.State == ArtifactState.Draft;

    /// <summary>"Codex · 5 min ago", with the exact time in <see cref="BylineTooltip"/>.</summary>
    public string Byline
    {
        get
        {
            if (_details is null) return "";
            var s = _details.Summary;
            var time = s.PublishedAt ?? s.CreatedAt;
            var who = string.IsNullOrWhiteSpace(s.Author) ? Strings.UnknownAuthor : s.Author!;
            return string.Concat(who, " · ", RelativeTime.Format(_clock.UtcNow, time));
        }
    }

    public string BylineTooltip => _details is null ? "" : RelativeTime.Exact(_details.Summary.PublishedAt ?? _details.Summary.CreatedAt);

    public IReadOnlyList<VersionChoice> Versions
    {
        get => _versions;
        private set => Set(ref _versions, value);
    }

    public VersionChoice? SelectedVersion
    {
        get => _selectedVersion;
        set
        {
            if (value is { Available: false })
            {
                // A version whose zip retention removed cannot be shown; the picker goes back to the shown one.
                Raise();
                return;
            }

            if (!Set(ref _selectedVersion, value)) return;
            Raise(nameof(CanDeleteVersion));
            UpdateUrl();
        }
    }

    /// <summary>The number of the version shown now (the current one while the live folder is shown); null for a draft.</summary>
    int? ShownVersion => _details is null || _details.Summary.CurrentVersion == 0
        ? null
        : _selectedVersion?.Version ?? _details.Summary.CurrentVersion;

    /// <summary>
    /// The shown version can be deleted: an older one always, the current one while another stored version is left to go
    /// back to. The only version goes with its artifact (the trash).
    /// </summary>
    public bool CanDeleteVersion
    {
        get
        {
            if (_details is null || ShownVersion is not { } shown) return false;
            return shown != _details.Summary.CurrentVersion || _details.Versions.Any(v => v.Version != shown && v.FileAvailable);
        }
    }

    /// <summary>The address the web view shows; null when nothing is selected.</summary>
    public Uri? Url
    {
        get => _url;
        private set => Set(ref _url, value);
    }

    /// <summary>An address the page tried to open and that was stopped; shown as a quiet line in the header.</summary>
    public string? BlockedUrl
    {
        get => _blockedUrl;
        private set => Set(ref _blockedUrl, value);
    }

    /// <summary>A short result line of the last action ("Path copied"), or null.</summary>
    public string? Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    /// <summary>The working folder changed while the live version is shown: the web view reloads.</summary>
    public event EventHandler? ReloadRequested;

    /// <summary>The policy for the current page: only the artifact's own hosts are allowed.</summary>
    public NavigationPolicy Policy => _details is null
        ? NavigationPolicy.Nothing
        : NavigationPolicy.ForArtifact(_details.Summary.Id, _settings.Current.ContentPort);

    /// <summary>Shows one artifact (null shows nothing). The live working folder is chosen.</summary>
    public async Task ShowAsync(string? id)
    {
        var generation = ++_loadGeneration;
        BlockedUrl = null;
        Status = null;
        if (id is null)
        {
            Apply(null, keepVersion: false);
            return;
        }

        ArtifactDetails? details;
        try
        {
            details = await _store.GetAsync(id);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("The artifact could not be read.", e);
            details = null;
        }

        if (generation != _loadGeneration) return;
        Apply(details, keepVersion: false);
    }

    /// <summary>
    /// Reads the shown artifact again after its metadata changed or a version was published. A new version switches the view
    /// to the live one; otherwise the chosen version stays.
    /// </summary>
    public async Task RefreshAsync(bool newVersion)
    {
        if (_details is null) return;
        var generation = _loadGeneration;
        ArtifactDetails? details;
        try
        {
            details = await _store.GetAsync(_details.Summary.Id);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("The artifact could not be read again.", e);
            return;
        }

        if (generation != _loadGeneration) return;
        if (details is null || details.Summary.DeletedAt is not null)
        {
            Apply(null, keepVersion: false);
            return;
        }

        var wasLive = _selectedVersion?.Version is null;
        Apply(details, keepVersion: !newVersion);
        if (newVersion && wasLive) ReloadRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>An agent writes into the working folder: reload once the writing pauses, if the live version is shown.</summary>
    public void OnWorkingFilesChanged()
    {
        if (_details is null || _selectedVersion?.Version is not null) return;
        var generation = ++_reloadGeneration;
        _ = ReloadLaterAsync(generation);
    }

    async Task ReloadLaterAsync(int generation)
    {
        if (ReloadDelay > TimeSpan.Zero) await Task.Delay(ReloadDelay);
        if (generation != _reloadGeneration || _details is null) return;
        ReloadRequested?.Invoke(this, EventArgs.Empty);
    }

    public void NoteBlocked(Uri address)
    {
        // The address is only shown and offered for the browser; nothing on the page decides what happens to it.
        BlockedUrl = address.AbsoluteUri.Length > 300 ? address.AbsoluteUri[..300] : address.AbsoluteUri;
    }

    public void DismissBlocked() => BlockedUrl = null;

    public void OpenBlockedInBrowser()
    {
        if (_blockedUrl is not null) _browser.Open(_blockedUrl);
        BlockedUrl = null;
    }

    public Task RenameAsync(string title)
    {
        var trimmed = title.Trim();
        if (_details is null || trimmed.Length == 0 || trimmed == _details.Summary.Title) return Task.CompletedTask;
        return UpdateAsync(new UpdateArtifactRequest(_details.Summary.Id, Title: trimmed));
    }

    public Task SetProjectAsync(string? project)
    {
        if (_details is null) return Task.CompletedTask;
        var value = project?.Trim() ?? "";
        if (value == (_details.Summary.Project ?? "")) return Task.CompletedTask;
        return UpdateAsync(new UpdateArtifactRequest(_details.Summary.Id, Project: value));
    }

    /// <summary>Puts the artifact into a category by name; null or empty takes it out of its category.</summary>
    public Task SetCategoryAsync(string? categoryName)
    {
        if (_details is null) return Task.CompletedTask;
        var value = categoryName?.Trim() ?? "";
        if (string.Equals(value, _details.Summary.CategoryName ?? "", StringComparison.OrdinalIgnoreCase)) return Task.CompletedTask;
        return UpdateAsync(new UpdateArtifactRequest(_details.Summary.Id, Category: value));
    }

    public Task AddTagAsync(string tag)
    {
        if (_details is null) return Task.CompletedTask;
        var value = tag.Trim().TrimStart('#').ToLowerInvariant();
        if (value.Length == 0 || _details.Summary.Tags.Contains(value, StringComparer.OrdinalIgnoreCase)) return Task.CompletedTask;
        return UpdateAsync(new UpdateArtifactRequest(_details.Summary.Id, Tags: [.. _details.Summary.Tags, value]));
    }

    public Task RemoveTagAsync(string tag)
    {
        if (_details is null || !_details.Summary.Tags.Contains(tag)) return Task.CompletedTask;
        return UpdateAsync(new UpdateArtifactRequest(_details.Summary.Id, Tags: _details.Summary.Tags.Where(t => t != tag).ToArray()));
    }

    /// <summary>The page in the owner's browser: the same address, served by the local content server.</summary>
    public void OpenInBrowser()
    {
        if (_url is not null) _browser.Open(_url.AbsoluteUri);
    }

    /// <summary>Opens the working folder in Explorer; an archived artifact is unpacked first.</summary>
    public async Task OpenFolderAsync()
    {
        if (_details is null) return;
        try
        {
            // An archived artifact has no working folder until it is unpacked; this also makes it hot.
            var path = await _store.OpenForEditAsync(_details.Summary.Id);
            _shell.OpenFolder(path);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Status = Strings.ActionFailed(e.Message);
            AppLog.Error("The folder of the artifact could not be opened.", e);
        }
    }

    /// <summary>The id of the shown artifact, the one AI agents use with the MCP tools.</summary>
    public string? ArtifactId => _details?.Summary.Id;

    /// <summary>Copies the id of the shown artifact, so the owner can tell an AI agent which artifact to work on.</summary>
    public async Task CopyIdAsync()
    {
        if (_details is null) return;
        await _clipboard.SetTextAsync(_details.Summary.Id);
        Status = Strings.IdCopied(_details.Summary.Id);
    }

    public async Task CopyPathAsync()
    {
        if (_details is null) return;
        await _clipboard.SetTextAsync(_details.WorkingPath);
        Status = Strings.PathCopied;
    }

    /// <summary>Asks, then moves the artifact to the trash. Returns true when it was moved.</summary>
    public async Task<bool> TrashAsync()
    {
        if (_details is null) return false;
        var id = _details.Summary.Id;
        if (!await _confirmer.ConfirmAsync(Strings.TrashTitle, Strings.TrashQuestion(Title), Strings.TrashConfirm)) return false;
        try
        {
            await _store.SoftDeleteAsync(id);
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Status = Strings.ActionFailed(e.Message);
            AppLog.Error("The artifact could not be moved to the trash.", e);
            return false;
        }
    }

    /// <summary>
    /// Asks, then deletes the shown version for good; for an old version among several the question has a tick box that
    /// deletes all the old ones. Returns true when something was deleted.
    /// </summary>
    public async Task<bool> DeleteVersionAsync()
    {
        if (_details is null || ShownVersion is not { } number || !CanDeleteVersion) return false;
        var id = _details.Summary.Id;
        var current = _details.Summary.CurrentVersion;
        int? back = number == current
            ? _details.Versions.Where(v => v.Version != number && v.FileAvailable).Max(v => v.Version)
            : null;
        var question = Strings.DeleteVersionQuestion(number, Title, back);
        var old = _details.Versions.Count(v => v.Version != current);
        var all = false;
        if (number != current && old > 1)
        {
            // An old version among several: a tick box offers to clear all the old ones at once.
            var answer = await _confirmer.ConfirmAsync(Strings.DeleteVersionTitle, question, Strings.DeleteVersionConfirm,
                Strings.DeleteOldVersionsOption(old, current));
            if (!answer.Confirmed) return false;
            all = answer.Option;
        }
        else if (!await _confirmer.ConfirmAsync(Strings.DeleteVersionTitle, question, Strings.DeleteVersionConfirm))
        {
            return false;
        }

        try
        {
            if (all)
            {
                var count = await _store.DeleteOldVersionsAsync(id);
                Status = Strings.OldVersionsDeleted(count, current);
            }
            else
            {
                await _store.DeleteVersionAsync(id, number);
                Status = Strings.VersionDeleted(number);
            }

            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Status = Strings.ActionFailed(e.Message);
            AppLog.Error("The version could not be deleted.", e);
            return false;
        }
    }

    async Task UpdateAsync(UpdateArtifactRequest request)
    {
        try
        {
            await _store.UpdateAsync(request);
            Status = null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Status = Strings.ActionFailed(e.Message);
            AppLog.Error("The artifact could not be changed.", e);
        }
    }

    void Apply(ArtifactDetails? details, bool keepVersion)
    {
        var keep = keepVersion ? _selectedVersion?.Version : null;
        _details = details;
        Versions = BuildVersions(details);
        _selectedVersion = Versions.FirstOrDefault(v => v.Version == keep && v.Available) ?? Versions.FirstOrDefault();
        Raise(nameof(SelectedVersion));
        Raise(nameof(CanDeleteVersion));
        Raise(nameof(Details));
        Raise(nameof(CurrentId));
        Raise(nameof(HasArtifact));
        Raise(nameof(Title));
        Raise(nameof(Project));
        Raise(nameof(CategoryId));
        Raise(nameof(CategoryName));
        Raise(nameof(Tags));
        Raise(nameof(IsDraft));
        Raise(nameof(Byline));
        Raise(nameof(BylineTooltip));
        Raise(nameof(Policy));
        UpdateUrl();
    }

    public void RefreshTime()
    {
        Raise(nameof(Byline));
        Versions = BuildVersions(_details);
        _selectedVersion = Versions.FirstOrDefault(v => v.Version == _selectedVersion?.Version) ?? Versions.FirstOrDefault();
        Raise(nameof(SelectedVersion));
    }

    IReadOnlyList<VersionChoice> BuildVersions(ArtifactDetails? details)
    {
        if (details is null) return [];
        var summary = details.Summary;
        var now = _clock.UtcNow;
        var list = new List<VersionChoice>();
        if (summary.State == ArtifactState.Draft || summary.CurrentVersion == 0)
        {
            list.Add(new VersionChoice(null, Strings.DraftVersionLabel, true));
            return list;
        }

        foreach (var version in details.Versions.OrderByDescending(v => v.Version))
        {
            var parts = new List<string> { "v" + version.Version };
            if (version.Version == summary.CurrentVersion) parts.Add(Strings.CurrentVersion);
            parts.Add(RelativeTime.Format(now, version.CreatedAt));
            if (!string.IsNullOrWhiteSpace(version.Note)) parts.Add(Shorten(version.Note!, 48));
            if (!version.FileAvailable && version.Version != summary.CurrentVersion) parts.Add(Strings.VersionRemoved);
            var label = string.Join(" · ", parts);
            if (version.Version == summary.CurrentVersion) list.Add(new VersionChoice(null, label, true));
            else list.Add(new VersionChoice(version.Version, label, version.FileAvailable));
        }

        if (list.All(v => v.Version is not null))
            list.Insert(0, new VersionChoice(null, "v" + summary.CurrentVersion + " · " + Strings.CurrentVersion, true));
        return list;
    }

    static string Shorten(string text, int max)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= max ? line : line[..(max - 1)] + "…";
    }

    void UpdateUrl()
    {
        if (_details is null)
        {
            Url = null;
            return;
        }

        var s = _details.Summary;
        var version = _selectedVersion?.Version;
        // An older version may have had another start page; the live one uses the current entry.
        var entry = version is { } number ? _details.Versions.FirstOrDefault(v => v.Version == number)?.Entry ?? s.Entry : s.Entry;
        Url = new Uri(ContentUrls.For(s.Id, version, entry, _settings.Current.ContentPort));
    }
}
