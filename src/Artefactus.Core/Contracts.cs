namespace Artefactus.Core;

/// <summary>How an artifact reached the store.</summary>
public enum ArtifactSource
{
    /// <summary>Created by an agent through the MCP server.</summary>
    Mcp,
    /// <summary>Copied from an existing file or folder (command line or the import_path tool).</summary>
    Import,
    /// <summary>Dropped onto the window by the owner.</summary>
    Drop,
}

/// <summary>A draft is being written by an agent (it is in the feed with a Draft badge and is viewed live from its working
/// folder); a published artifact has at least one version.</summary>
public enum ArtifactState
{
    Draft,
    Published,
}

/// <summary>One row of the feed. Times are UTC. <see cref="Headline"/> is the big word of the card as its author gave it
/// (see <see cref="CardCopy"/>); null for an artifact without one, whose card takes the word from the title.</summary>
public sealed record ArtifactSummary(
    string Id,
    string Title,
    string? Description,
    string? Project,
    string? CategoryId,
    string? CategoryName,
    IReadOnlyList<string> Tags,
    string? Author,
    ArtifactSource Source,
    ArtifactState State,
    string Entry,
    int CurrentVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? OpenedAt,
    bool Seen,
    bool Hot,
    long SizeBytes,
    DateTimeOffset? DeletedAt,
    string? Headline = null);

/// <summary>One published version. <see cref="FileAvailable"/> is false once retention removed its zip. <see cref="Entry"/> is
/// the start page of this version (use it for the http://&lt;id&gt;-v&lt;n&gt;.localhost/ address).</summary>
public sealed record ArtifactVersionInfo(
    int Version,
    DateTimeOffset CreatedAt,
    string? Note,
    string? Author,
    long SizeBytes,
    string? Sha256,
    bool FileAvailable,
    string Entry = "index.html");

/// <summary>An artifact with its version history. <see cref="WorkingPath"/> is the absolute path of its current/ folder.</summary>
public sealed record ArtifactDetails(
    ArtifactSummary Summary,
    IReadOnlyList<ArtifactVersionInfo> Versions,
    string WorkingPath);

/// <summary>A file sent inline by an agent: exactly one of <see cref="Text"/> (UTF-8) or <see cref="Bytes"/> is set.
/// <see cref="Path"/> is relative to the artifact folder and uses forward slashes.</summary>
public sealed record ArtifactFile(string Path, string? Text, byte[]? Bytes);

/// <summary>Creates an artifact. With <see cref="Files"/> the artifact is published at once; without them it stays a draft
/// whose working folder the caller fills before publishing. Category is a name; an unknown name creates the category.
/// <see cref="Id"/> is an optional client-chosen ULID: repeating a create with the same id and the same content returns the
/// existing artifact, a different content under that id is refused.</summary>
public sealed record CreateArtifactRequest(
    string Title,
    string? Description = null,
    string? Project = null,
    string? Category = null,
    IReadOnlyList<string>? Tags = null,
    string? Author = null,
    ArtifactSource Source = ArtifactSource.Mcp,
    IReadOnlyList<ArtifactFile>? Files = null,
    string? Entry = null,
    string? Id = null,
    string? Headline = null);

/// <summary>Changes an artifact. For text fields null means "leave as is" and an empty string means "clear".
/// Tags, when not null, replace the whole set. Files, when not null, are written into the working folder
/// (all other files are removed first when <see cref="ReplaceAll"/> is true) and a new version is published. A new
/// <see cref="Entry"/> also publishes a new version.</summary>
public sealed record UpdateArtifactRequest(
    string Id,
    string? Title = null,
    string? Description = null,
    string? Project = null,
    string? Category = null,
    IReadOnlyList<string>? Tags = null,
    IReadOnlyList<ArtifactFile>? Files = null,
    bool ReplaceAll = false,
    string? Note = null,
    string? Author = null,
    string? Entry = null,
    string? Headline = null);

public sealed record CreateResult(string Id, ArtifactState State, string WorkingPath, int Version, IReadOnlyList<string> Warnings);

public sealed record PublishResult(string Id, int Version, IReadOnlyList<string> Warnings);

/// <summary>Feed query. Results are newest first by the last publication (a draft by its creation), ties by id; the trash
/// (<see cref="Deleted"/> true) is ordered by the time of deletion. <see cref="Cursor"/> is opaque (keyset). Drafts are listed
/// unless <see cref="IncludeDrafts"/> is false. <see cref="Text"/> matches title, headline, description and project, ignoring case;
/// it is a plain substring (no wildcards). <see cref="Limit"/> is clamped to 1..200.</summary>
public sealed record ArtifactQuery(
    string? Project = null,
    string? CategoryId = null,
    string? Tag = null,
    string? Text = null,
    bool Deleted = false,
    int Limit = 40,
    string? Cursor = null,
    bool IncludeDrafts = true);

public sealed record ArtifactPage(IReadOnlyList<ArtifactSummary> Items, string? NextCursor);

public sealed record CategoryInfo(string Id, string Name, int Sort, int Count);

public sealed record FacetCount(string Value, int Count);

/// <summary>Distinct values in use, for filters and for agents choosing existing names. Counts include drafts and exclude the
/// trash; every category is listed, also with a count of zero.</summary>
public sealed record Facets(IReadOnlyList<FacetCount> Projects, IReadOnlyList<CategoryInfo> Categories, IReadOnlyList<FacetCount> Tags);

public enum ArtifactChangeKind
{
    DraftCreated,
    Published,
    MetadataChanged,
    Seen,
    Archived,
    Unarchived,
    Deleted,
    Restored,
    Purged,
    WorkingFilesChanged,
    CategoriesChanged,
    /// <summary>The owner removed one version; <see cref="ArtifactChange.Version"/> is its number.</summary>
    VersionDeleted,
}

/// <summary>Raised by the store after the change is committed. <see cref="Id"/> is null for <see cref="ArtifactChangeKind.CategoriesChanged"/>.</summary>
public sealed record ArtifactChange(ArtifactChangeKind Kind, string? Id, int Version = 0);

/// <summary>A file of an artifact ready to be served: either from the working folder or from a version zip. The caller disposes <see cref="Content"/>.</summary>
public sealed record ContentFile(Stream Content, long Length, string ContentType, bool Immutable);

/// <summary>One file of an artifact: its path relative to the artifact folder (forward slashes) and its size in bytes.</summary>
public sealed record ArtifactFileInfo(string Path, long Size);

/// <summary>A style pack under styles/&lt;id&gt;/.</summary>
public sealed record StylePack(
    string Id,
    string Name,
    string Description,
    string? Source,
    string? License,
    string? Attribution,
    IReadOnlyList<StyleTemplate> Templates,
    bool HasKit);

/// <summary>A template of a style pack: <see cref="FileName"/> under templates/.</summary>
public sealed record StyleTemplate(string Name, string Title, string FileName);
