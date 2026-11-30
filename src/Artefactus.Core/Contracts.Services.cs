namespace Artefactus.Core;

/// <summary>
/// The artifact store: SQLite metadata plus a folder per artifact (current/ and versions/*.zip). Every operation on one
/// artifact is serialized; events are raised after the database transaction commits. Agents never delete: deletion is
/// the owner's soft delete from the window.
/// </summary>
public interface IArtifactStore
{
    event EventHandler<ArtifactChange>? Changed;

    Task<CreateResult> CreateAsync(CreateArtifactRequest request, CancellationToken ct = default);

    /// <summary>Zips the working folder into the next version and makes it current.</summary>
    Task<PublishResult> PublishAsync(string id, string? note = null, string? author = null, CancellationToken ct = default);

    /// <summary>Makes the artifact hot (unpacks it when archived) and returns the absolute path of its working folder.</summary>
    Task<string> OpenForEditAsync(string id, CancellationToken ct = default);

    /// <summary>Applies metadata changes and, when files are given, publishes a new version. Returns the current version.</summary>
    Task<PublishResult> UpdateAsync(UpdateArtifactRequest request, CancellationToken ct = default);

    /// <summary>Copies an existing HTML file or folder (read-only source) into a new artifact and publishes it.</summary>
    Task<PublishResult> ImportAsync(string sourcePath, CreateArtifactRequest metadata, CancellationToken ct = default);

    Task<ArtifactDetails?> GetAsync(string id, CancellationToken ct = default);

    Task<ArtifactPage> ListAsync(ArtifactQuery query, CancellationToken ct = default);

    Task<Facets> GetFacetsAsync(CancellationToken ct = default);

    /// <summary>The owner looked at the artifact: seen = true, opened_at = now.</summary>
    Task MarkSeenAsync(string id, CancellationToken ct = default);

    /// <summary>Opens a file for the viewer. <paramref name="version"/> null = the working folder (the artifact is made hot).
    /// An empty <paramref name="relativePath"/> (or one ending with a slash) opens the entry page (index.html of the folder).
    /// Returns null for a missing file, a path outside the artifact, a deleted artifact or a removed version.</summary>
    Task<ContentFile?> OpenContentAsync(string id, int? version, string relativePath, CancellationToken ct = default);

    Task SoftDeleteAsync(string id, CancellationToken ct = default);

    Task RestoreAsync(string id, CancellationToken ct = default);

    /// <summary>Removes a trashed artifact for good (database rows, folder, thumbnails). Only for artifacts in the trash.</summary>
    Task PurgeAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// The owner removes one version for good: its zip and its thumbnails. Removing the current version takes the artifact
    /// back to the newest version still stored; the only stored version cannot be removed (the artifact itself goes to the
    /// trash instead). The number of a removed version is never used again.
    /// </summary>
    Task DeleteVersionAsync(string id, int version, CancellationToken ct = default);

    /// <summary>
    /// The owner removes every version but the current one for good (zips, thumbnails, the lines of versions that
    /// retention had already emptied). Returns how many went; their numbers are never used again.
    /// </summary>
    Task<int> DeleteOldVersionsAsync(string id, CancellationToken ct = default);

    Task<IReadOnlyList<CategoryInfo>> GetCategoriesAsync(CancellationToken ct = default);

    Task<CategoryInfo> CreateCategoryAsync(string name, CancellationToken ct = default);

    Task RenameCategoryAsync(string id, string name, CancellationToken ct = default);

    /// <summary>Removes the category; its artifacts stay, without a category.</summary>
    Task DeleteCategoryAsync(string id, CancellationToken ct = default);

    /// <summary>Moves every artifact of <paramref name="fromId"/> into <paramref name="intoId"/> and removes the first.</summary>
    Task MergeCategoriesAsync(string fromId, string intoId, CancellationToken ct = default);

    /// <summary>The files of the working folder (<paramref name="version"/> null; read from the current version zip while the
    /// artifact is archived, without unpacking it) or of a stored version. Null for an unknown artifact or a removed version.</summary>
    Task<IReadOnlyList<ArtifactFileInfo>?> ListFilesAsync(string id, int? version = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ArtifactFileInfo>?>(null);

    /// <summary>Like <see cref="OpenContentAsync"/>, but never unpacks an archived artifact (it reads the current version zip
    /// instead) and serves deleted artifacts too. For agents reading files and for previews of the trash.</summary>
    Task<ContentFile?> ReadFileAsync(string id, int? version, string relativePath, CancellationToken ct = default) =>
        OpenContentAsync(id, version, relativePath, ct);

    /// <summary>How many published artifacts outside the trash the owner has not looked at since their last publication
    /// (the unread dot of the tray). Drafts are not counted. The default pages through <see cref="ListAsync"/>.</summary>
    async Task<int> CountUnreadAsync(CancellationToken ct = default)
    {
        var count = 0;
        string? cursor = null;
        do
        {
            var page = await ListAsync(new ArtifactQuery(Limit: 200, Cursor: cursor, IncludeDrafts: false), ct).ConfigureAwait(false);
            count += page.Items.Count(i => !i.Seen && i.State == ArtifactState.Published && i.DeletedAt is null);
            cursor = page.NextCursor;
        } while (cursor is not null);

        return count;
    }
}

/// <summary>Periodic housekeeping: empty old drafts to the trash, version retention, archiving of cold artifacts, purge of
/// the old trash. Drafts are never published automatically.</summary>
public interface IStoreMaintenance
{
    Task RunOnceAsync(CancellationToken ct = default);
}

/// <summary>The style packs found under the styles folder and the owner's main style.</summary>
public interface IStyleRegistry
{
    IReadOnlyList<StylePack> Packs { get; }

    string MainStyleId { get; }

    StylePack? Get(string id);

    void SetMainStyle(string id);

    /// <summary>GUIDE.md of the pack, or null.</summary>
    string? ReadGuide(string id);

    /// <summary>The template HTML, or null.</summary>
    string? ReadTemplate(string id, string name);

    /// <summary>Absolute path of a file under styles/&lt;id&gt;/templates/ (for preview), or null.</summary>
    string? TemplatePath(string id, string name);

    /// <summary>Absolute path of a kit file (served as /_kit/&lt;id&gt;/&lt;path&gt;), or null if missing or outside the kit.</summary>
    string? KitFilePath(string id, string relativePath);

    /// <summary>The files of the pack's kit as paths relative to kit/ (forward slashes); empty without a kit.</summary>
    IReadOnlyList<string> KitFiles(string id) => [];
}

public interface ISettingsStore
{
    ArtefactusSettings Current { get; }

    event EventHandler<ArtefactusSettings>? Changed;

    void Update(Func<ArtefactusSettings, ArtefactusSettings> change);
}

/// <summary>The secret token that LAN clients send as "Authorization: Bearer &lt;token&gt;". Stored with DPAPI.</summary>
public interface ILanTokenStore
{
    string GetOrCreate();

    string Regenerate();
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
