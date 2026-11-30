using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace Artefactus.Core.Storage;

/// <summary>One semaphore per artifact id: every operation on an artifact's folder and rows runs under it.</summary>
internal sealed class KeyedLocks
{
    readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);

    public async Task<IDisposable> AcquireAsync(string key, CancellationToken ct)
    {
        var gate = _gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        return new Releaser(gate);
    }

    sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) gate.Release();
        }
    }
}

/// <summary>Switches of the store that tests turn off for deterministic runs.</summary>
internal sealed record StoreOptions
{
    /// <summary>Watch the working folders and raise <see cref="ArtifactChangeKind.WorkingFilesChanged"/> when agents write into them.</summary>
    public bool WatchWorkingFolders { get; init; } = true;

    public TimeSpan WatchDebounce { get; init; } = TimeSpan.FromMilliseconds(400);

    /// <summary>Apply version retention in the background after each publication.</summary>
    public bool BackgroundRetention { get; init; } = true;
}

/// <summary>Hooks for tests: <see cref="Step"/> is called between the steps of a publication ("snapshot", "zip", "move", "commit").</summary>
internal sealed class StoreTestHooks
{
    public Action<string>? Step { get; set; }
}

/// <summary>Thrown by a test hook to stop an operation as a crash would: no cleanup runs.</summary>
internal sealed class SimulatedCrashException(string step) : Exception("Simulated crash after " + step + ".");

/// <summary>An artifact row with the columns the public summary does not carry.</summary>
internal sealed record ArtifactRow(ArtifactSummary Summary, string SortAt, string? TouchedAt, string? CreateHash)
{
    public string Id => Summary.Id;
    public bool Hot => Summary.Hot;
    public bool Deleted => Summary.DeletedAt is not null;
    public int CurrentVersion => Summary.CurrentVersion;
}

internal sealed record VersionRow(int Version, string CreatedAt, string? Note, string? Author, long SizeBytes, string? Sha256,
    string Entry, int FileCount)
{
    public bool Available => SizeBytes >= 0;

    public ArtifactVersionInfo ToInfo() =>
        new(Version, IsoTime.Parse(CreatedAt), Note, Author, SizeBytes, Sha256, Available, Entry);
}

/// <summary>A file sent inline, checked and turned into bytes.</summary>
internal sealed record PreparedFile(string Path, byte[] Bytes);

internal static class Rows
{
    public const string SelectSummary = """
        SELECT a.id, a.title, a.description, a.project, a.category_id, c.name, a.author, a.source, a.state, a.entry,
               a.current_version, a.created_at, a.updated_at, a.published_at, a.opened_at, a.seen, a.hot, a.size_bytes,
               a.deleted_at, (SELECT group_concat(t.tag, char(31)) FROM artifact_tags t WHERE t.artifact_id = a.id),
               a.sort_at, a.touched_at, a.create_hash, a.headline
        FROM artifacts a LEFT JOIN categories c ON c.id = a.category_id
        """;

    public static ArtifactRow? Artifact(SqliteConnection connection, SqliteTransaction? transaction, string id) =>
        Sql.Command(connection, transaction, SelectSummary + " WHERE a.id = @id").With("@id", id).Single(Read);

    public static ArtifactRow Read(SqliteDataReader r)
    {
        IReadOnlyList<string> tags = r.IsDBNull(19)
            ? []
            : r.GetString(19).Split('\u001f', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToArray();
        var summary = new ArtifactSummary(
            r.GetString(0),
            r.GetString(1),
            r.StringOrNull(2),
            r.StringOrNull(3),
            r.StringOrNull(4),
            r.StringOrNull(5),
            tags,
            r.StringOrNull(6),
            SourceFrom(r.GetString(7)),
            r.GetString(8) == "published" ? ArtifactState.Published : ArtifactState.Draft,
            r.GetString(9),
            r.GetInt32(10),
            IsoTime.Parse(r.GetString(11)),
            IsoTime.Parse(r.GetString(12)),
            IsoTime.ParseOrNull(r.StringOrNull(13)),
            IsoTime.ParseOrNull(r.StringOrNull(14)),
            r.GetInt64(15) != 0,
            r.GetInt64(16) != 0,
            r.GetInt64(17),
            IsoTime.ParseOrNull(r.StringOrNull(18)),
            r.StringOrNull(23));
        return new ArtifactRow(summary, r.GetString(20), r.StringOrNull(21), r.StringOrNull(22));
    }

    /// <summary>The versions of an artifact, newest first, without those the owner removed.</summary>
    public static List<VersionRow> Versions(SqliteConnection connection, SqliteTransaction? transaction, string id) =>
        Sql.Command(connection, transaction,
                "SELECT version, created_at, note, author, size_bytes, sha256, entry, file_count FROM versions " +
                "WHERE artifact_id = @id AND deleted_at IS NULL ORDER BY version DESC")
            .With("@id", id)
            .List(r => new VersionRow(r.GetInt32(0), r.GetString(1), r.StringOrNull(2), r.StringOrNull(3), r.GetInt64(4),
                r.StringOrNull(5), r.GetString(6), r.GetInt32(7)));

    /// <summary>The numbers of the versions the owner removed: their rows stay so that the numbers are not used again.</summary>
    public static HashSet<int> RemovedByOwner(SqliteConnection connection, SqliteTransaction? transaction, string id) =>
        [.. Sql.Command(connection, transaction, "SELECT version FROM versions WHERE artifact_id = @id AND deleted_at IS NOT NULL")
            .With("@id", id).List(r => r.GetInt32(0))];

    public static VersionRow? Version(SqliteConnection connection, SqliteTransaction? transaction, string id, int version) =>
        Versions(connection, transaction, id).FirstOrDefault(v => v.Version == version);

    public static string SourceWord(ArtifactSource source) => source switch
    {
        ArtifactSource.Import => "import",
        ArtifactSource.Drop => "drop",
        _ => "mcp",
    };

    static ArtifactSource SourceFrom(string word) => word switch
    {
        "import" => ArtifactSource.Import,
        "drop" => ArtifactSource.Drop,
        _ => ArtifactSource.Mcp,
    };
}
