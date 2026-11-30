using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Artefactus.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Artefactus.Core;

/// <summary>
/// The SQLite + file system implementation of <see cref="IArtifactStore"/> and its housekeeping. Open it with
/// <see cref="OpenAsync"/>, which creates the data folders, migrates the database and repairs what a crash left behind.
/// Every operation on one artifact runs under that artifact's lock; events are raised after the lock is released.
/// The store deletes files only strictly inside its store and thumbnails folders.
/// </summary>
public sealed partial class ArtifactStore : IArtifactStore, IStoreMaintenance, IDisposable
{
    readonly ArtefactusPaths _paths;
    readonly ISettingsStore _settings;
    readonly IClock _clock;
    readonly StoreOptions _options;
    readonly ArtifactDatabase _db;
    readonly KeyedLocks _locks = new();
    readonly string[] _deletableRoots;
    readonly Channel<string> _retentionQueue = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    readonly CancellationTokenSource _stopping = new();
    Task _retentionLoop = Task.CompletedTask;
    int _pendingRetention;
    int _disposed;

    ArtifactStore(ArtefactusPaths paths, ISettingsStore settings, IClock clock, StoreOptions options, ArtifactDatabase db)
    {
        _paths = paths;
        _settings = settings;
        _clock = clock;
        _options = options;
        _db = db;
        _deletableRoots = [paths.Store, paths.Thumbs];
    }

    public static Task<ArtifactStore> OpenAsync(ArtefactusPaths paths, ISettingsStore settings, IClock? clock = null,
        CancellationToken ct = default) => OpenAsync(paths, settings, clock, null, ct);

    internal static Task<ArtifactStore> OpenAsync(ArtefactusPaths paths, ISettingsStore settings, IClock? clock, StoreOptions? options,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(settings);
        return Task.Run(async () =>
        {
            Directory.CreateDirectory(paths.Root);
            Directory.CreateDirectory(paths.Store);
            Directory.CreateDirectory(paths.Thumbs);
            Directory.CreateDirectory(paths.Logs);
            Log.InitializeIfUnset(paths.Logs);
            var db = ArtifactDatabase.Open(paths.Database);
            var store = new ArtifactStore(paths, settings, clock ?? SystemClock.Instance, options ?? new StoreOptions(), db);
            try
            {
                await store.ReconcileAsync(ct).ConfigureAwait(false);
                store.Start();
                return store;
            }
            catch
            {
                store.Dispose();
                throw;
            }
        }, ct);
    }

    public event EventHandler<ArtifactChange>? Changed;

    internal StoreTestHooks Hooks { get; } = new();

    internal ArtifactDatabase Database => _db;

    void Start()
    {
        if (_options.BackgroundRetention) _retentionLoop = Task.Run(RetentionLoopAsync);
        if (_options.WatchWorkingFolders) StartWatcher();
    }

    // ---------------------------------------------------------------- reads

    public Task<ArtifactDetails?> GetAsync(string id, CancellationToken ct = default) => Task.Run(() =>
    {
        if (!TryCanonicalId(id, out var key)) return null;
        return _db.Read(connection =>
        {
            var row = Rows.Artifact(connection, null, key);
            if (row is null) return null;
            var versions = Rows.Versions(connection, null, key).Select(v => v.ToInfo()).ToList();
            return new ArtifactDetails(row.Summary, versions, _paths.WorkingFolder(key));
        });
    }, ct);

    public Task<ArtifactPage> ListAsync(ArtifactQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Task.Run(() => _db.Read(connection => List(connection, query)), ct);
    }

    ArtifactPage List(SqliteConnection connection, ArtifactQuery query)
    {
        var limit = Math.Clamp(query.Limit, 1, 200);
        var key = query.Deleted ? "a.deleted_at" : "a.sort_at";
        var sql = new StringBuilder(Rows.SelectSummary).Append(" WHERE ");
        sql.Append(query.Deleted ? "a.deleted_at IS NOT NULL" : "a.deleted_at IS NULL");
        using var command = connection.CreateCommand();
        if (!query.IncludeDrafts) sql.Append(" AND a.state = 'published'");
        if (!string.IsNullOrWhiteSpace(query.Project))
        {
            sql.Append(" AND a.project = @project COLLATE NOCASE");
            command.Parameters.AddWithValue("@project", query.Project.Trim());
        }

        if (!string.IsNullOrWhiteSpace(query.CategoryId))
        {
            sql.Append(" AND a.category_id = @category");
            command.Parameters.AddWithValue("@category", query.CategoryId.Trim().ToUpperInvariant());
        }

        if (!string.IsNullOrWhiteSpace(query.Tag))
        {
            sql.Append(" AND EXISTS (SELECT 1 FROM artifact_tags t WHERE t.artifact_id = a.id AND t.tag = @tag)");
            command.Parameters.AddWithValue("@tag", query.Tag.Trim().ToLowerInvariant());
        }

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            // A plain substring: instr() has no wildcards, so '%' and '_' in the text match themselves.
            sql.Append(" AND (instr(ulower(a.title), @text) > 0 OR instr(ulower(coalesce(a.description, '')), @text) > 0" +
                " OR instr(ulower(coalesce(a.project, '')), @text) > 0 OR instr(ulower(coalesce(a.headline, '')), @text) > 0)");
            command.Parameters.AddWithValue("@text", query.Text.Trim().ToLowerInvariant());
        }

        if (!string.IsNullOrEmpty(query.Cursor))
        {
            var (afterKey, afterId) = DecodeCursor(query.Cursor, query.Deleted);
            sql.Append($" AND ({key} < @afterKey OR ({key} = @afterKey AND a.id < @afterId))");
            command.Parameters.AddWithValue("@afterKey", afterKey);
            command.Parameters.AddWithValue("@afterId", afterId);
        }

        sql.Append($" ORDER BY {key} DESC, a.id DESC LIMIT @limit");
        command.Parameters.AddWithValue("@limit", limit + 1);
        command.CommandText = sql.ToString();

        var rows = new List<ArtifactRow>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read()) rows.Add(Rows.Read(reader));
        }

        string? next = null;
        if (rows.Count > limit)
        {
            rows.RemoveAt(rows.Count - 1);
            var last = rows[^1];
            var lastKey = query.Deleted ? IsoTime.OrNull(last.Summary.DeletedAt)! : last.SortAt;
            next = EncodeCursor(query.Deleted, lastKey, last.Id);
        }

        return new ArtifactPage(rows.Select(r => r.Summary).ToList(), next);
    }

    static string EncodeCursor(bool trash, string key, string id) =>
        Base64Url.Encode(Encoding.UTF8.GetBytes((trash ? "t" : "f") + "|" + key + "|" + id));

    static (string Key, string Id) DecodeCursor(string cursor, bool trash)
    {
        var bytes = Base64Url.TryDecode(cursor);
        var parts = bytes is null ? [] : Encoding.UTF8.GetString(bytes).Split('|');
        if (parts.Length != 3 || parts[0] != (trash ? "t" : "f") || !TryCanonicalId(parts[2], out var id) ||
            !DateTimeOffset.TryParse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _))
            throw ArtefactusException.Invalid("The cursor is not valid for this list.", "Start again without a cursor.");
        return (parts[1], id);
    }

    public Task<Facets> GetFacetsAsync(CancellationToken ct = default) => Task.Run(() => _db.Read(connection =>
    {
        var projects = Sql.Command(connection, null,
                "SELECT min(project), count(*) FROM artifacts WHERE deleted_at IS NULL AND project IS NOT NULL AND project <> '' " +
                "GROUP BY project COLLATE NOCASE ORDER BY count(*) DESC, min(project) COLLATE NOCASE")
            .List(r => new FacetCount(r.GetString(0), r.GetInt32(1)));
        var tags = Sql.Command(connection, null,
                "SELECT t.tag, count(*) FROM artifact_tags t JOIN artifacts a ON a.id = t.artifact_id WHERE a.deleted_at IS NULL " +
                "GROUP BY t.tag ORDER BY count(*) DESC, t.tag")
            .List(r => new FacetCount(r.GetString(0), r.GetInt32(1)));
        return new Facets(projects, Categories(connection, null), tags);
    }), ct);

    public Task<int> CountUnreadAsync(CancellationToken ct = default) => Task.Run(() => _db.Read(connection =>
        (int)Sql.Command(connection, null,
                "SELECT count(*) FROM artifacts WHERE state = 'published' AND deleted_at IS NULL AND seen = 0")
            .Number()), ct);

    public Task MarkSeenAsync(string id, CancellationToken ct = default) => Task.Run(async () =>
    {
        var key = RequireId(id);
        using (await _locks.AcquireAsync(key, ct).ConfigureAwait(false))
        {
            var updated = await _db.WriteAsync((connection, transaction) =>
                Sql.Command(connection, transaction, "UPDATE artifacts SET seen = 1, opened_at = @now WHERE id = @id")
                    .With("@now", Now()).With("@id", key).Execute(), ct).ConfigureAwait(false);
            if (updated == 0) throw ArtefactusException.Missing(key);
        }

        Raise([new ArtifactChange(ArtifactChangeKind.Seen, key)]);
    }, ct);

    // ---------------------------------------------------------------- helpers

    string Now() => IsoTime.Of(_clock.UtcNow);

    ArtifactRow LoadRow(string id) => _db.Read(connection => Rows.Artifact(connection, null, id)) ?? throw ArtefactusException.Missing(id);

    static ArtifactRow RequireLive(ArtifactRow row) =>
        row.Deleted
            ? throw new ArtefactusException(ArtefactusException.InTrash, $"The artifact '{row.Id}' is in the owner's trash.",
                "Create a new artifact instead; only the owner can restore it.")
            : row;

    /// <summary>The canonical form of an artifact id: an upper-case ULID.</summary>
    internal static bool TryCanonicalId(string? id, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(id)) return false;
        var text = id.Trim();
        if (!Ulid.TryParse(text, out var ulid)) return false;
        var formatted = ulid.ToString();
        if (!string.Equals(formatted, text, StringComparison.OrdinalIgnoreCase)) return false;
        canonical = formatted;
        return true;
    }

    static string RequireId(string? id) =>
        TryCanonicalId(id, out var key)
            ? key
            : throw new ArtefactusException(ArtefactusException.NotFound, $"'{id}' is not an artifact id.",
                "Ids are 26-character ULIDs as returned by create_artifact or list_artifacts.");

    void Raise(IEnumerable<ArtifactChange> changes)
    {
        foreach (var change in changes)
        {
            try
            {
                Changed?.Invoke(this, change);
            }
            catch (Exception error)
            {
                Log.Error($"A handler of the store event {change.Kind} failed.", error);
            }
        }
    }

    void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path)) PathRules.DeleteInside(_deletableRoots, path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Warn($"Could not remove {path}: {error.Message}");
        }
    }

    // ---------------------------------------------------------------- background retention

    void ScheduleRetention(string id)
    {
        if (!_options.BackgroundRetention || Volatile.Read(ref _disposed) != 0) return;
        Interlocked.Increment(ref _pendingRetention);
        if (!_retentionQueue.Writer.TryWrite(id)) Interlocked.Decrement(ref _pendingRetention);
    }

    async Task RetentionLoopAsync()
    {
        try
        {
            await foreach (var id in _retentionQueue.Reader.ReadAllAsync(_stopping.Token).ConfigureAwait(false))
            {
                try
                {
                    await ApplyRetentionAsync(id, _stopping.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception error)
                {
                    Log.Error($"Version retention of {id} failed.", error);
                }
                finally
                {
                    Interlocked.Decrement(ref _pendingRetention);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }

    /// <summary>Waits until the retention queued by publications has run (tests).</summary>
    internal async Task WaitForBackgroundAsync()
    {
        for (var i = 0; i < 1000 && Volatile.Read(ref _pendingRetention) > 0; i++) await Task.Delay(10).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        StopWatcher();
        _retentionQueue.Writer.TryComplete();
        try
        {
            if (!_retentionLoop.Wait(TimeSpan.FromSeconds(5))) _stopping.Cancel();
        }
        catch (AggregateException)
        {
            // Logged by the loop.
        }

        _stopping.Cancel();
        _stopping.Dispose();
    }
}
