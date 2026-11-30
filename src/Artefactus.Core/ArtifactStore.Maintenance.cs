using System.Collections.Concurrent;
using System.Globalization;
using Artefactus.Core.Storage;

namespace Artefactus.Core;

public sealed partial class ArtifactStore
{
    static readonly TimeSpan EmptyDraftAge = TimeSpan.FromDays(1);

    /// <summary>
    /// One housekeeping round: empty drafts older than a day go to the trash, version zips beyond KeepVersions or older than
    /// KeepVersionDays are removed (never the current one), artifacts untouched for ArchiveAfterDays are archived when their
    /// folder equals the last version, and the trash older than TrashDays is purged. One artifact's failure is logged and skipped.
    /// </summary>
    public Task RunOnceAsync(CancellationToken ct = default) => Task.Run(async () =>
    {
        var settings = _settings.Current;
        var ids = _db.Read(connection => Sql.Command(connection, null, "SELECT id FROM artifacts ORDER BY id").List(r => r.GetString(0)));
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            var events = new List<ArtifactChange>();
            try
            {
                using (await _locks.AcquireAsync(id, ct).ConfigureAwait(false))
                {
                    await MaintainLockedAsync(id, settings, events, ct).ConfigureAwait(false);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.Error($"Housekeeping of {id} failed.", error);
            }

            Raise(events);
        }
    }, ct);

    async Task MaintainLockedAsync(string id, ArtefactusSettings settings, List<ArtifactChange> events, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var row = _db.Read(connection => Rows.Artifact(connection, null, id));
        if (row is null) return;

        if (row.Deleted)
        {
            if (row.Summary.DeletedAt < now - TimeSpan.FromDays(Math.Max(1, settings.TrashDays)))
            {
                await PurgeLockedAsync(id, events, ct).ConfigureAwait(false);
                return;
            }
        }
        else if (row.Summary.State == ArtifactState.Draft && row.CurrentVersion == 0 &&
                 row.Summary.CreatedAt < now - EmptyDraftAge && LastTouch(row) < now - EmptyDraftAge &&
                 ListWorkingTolerant(_paths.WorkingFolder(id)).Count == 0)
        {
            await SoftDeleteLockedAsync(id, events, ct).ConfigureAwait(false);
            return;
        }

        await ApplyRetentionLockedAsync(id, settings, ct).ConfigureAwait(false);

        if (row.Hot && LastTouch(row) < now - TimeSpan.FromDays(Math.Max(1, settings.ArchiveAfterDays)))
            await TryArchiveLockedAsync(row, events, ct).ConfigureAwait(false);
    }

    /// <summary>The last moment anyone used the artifact: created, published, opened by the owner or made hot for an agent.</summary>
    static DateTimeOffset LastTouch(ArtifactRow row)
    {
        var last = row.Summary.CreatedAt;
        if (row.Summary.PublishedAt is { } published && published > last) last = published;
        if (row.Summary.OpenedAt is { } opened && opened > last) last = opened;
        if (IsoTime.ParseOrNull(row.TouchedAt) is { } touched && touched > last) last = touched;
        return last;
    }

    async Task ApplyRetentionAsync(string id, CancellationToken ct)
    {
        using (await _locks.AcquireAsync(id, ct).ConfigureAwait(false))
        {
            await ApplyRetentionLockedAsync(id, _settings.Current, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Keeps at most KeepVersions version zips (the newest) and none older than KeepVersionDays, but always the current one.
    /// A removed version keeps its row with size -1 so that the history of numbers stays visible. Rows first, files after.
    /// </summary>
    async Task ApplyRetentionLockedAsync(string id, ArtefactusSettings settings, CancellationToken ct)
    {
        var row = _db.Read(connection => Rows.Artifact(connection, null, id));
        if (row is null) return;
        var available = _db.Read(connection => Rows.Versions(connection, null, id)).Where(v => v.Available).ToList();
        var keep = Math.Max(1, settings.KeepVersions);
        var oldest = _clock.UtcNow - TimeSpan.FromDays(Math.Max(1, settings.KeepVersionDays));
        var remove = new List<int>();
        for (var i = 0; i < available.Count; i++)
        {
            var version = available[i];
            if (version.Version == row.CurrentVersion) continue;
            if (i >= keep || IsoTime.Parse(version.CreatedAt) < oldest) remove.Add(version.Version);
        }

        if (remove.Count == 0) return;
        await _db.WriteAsync((connection, transaction) =>
        {
            foreach (var number in remove)
                Sql.Command(connection, transaction, "UPDATE versions SET size_bytes = -1 WHERE artifact_id = @id AND version = @version")
                    .With("@id", id).With("@version", number).Execute();
        }, ct).ConfigureAwait(false);

        foreach (var number in remove)
        {
            TryDelete(_paths.VersionZip(id, number));
            DeleteThumbnails(id, number);
        }

        Log.Info($"Retention removed {remove.Count} old version(s) of {id}.");
    }

    // ---------------------------------------------------------------- start-up repair

    /// <summary>
    /// Repairs what a crash may have left: a missing current zip is rebuilt from the working folder when it still matches,
    /// otherwise the artifact falls back to its newest stored version (or to a draft); zips newer than the current version
    /// and leftovers of interrupted steps (.tmp-*) are removed; the hot flag follows the working folder. Folders without
    /// a row are only logged, never removed.
    /// </summary>
    async Task ReconcileAsync(CancellationToken ct)
    {
        var ids = _db.Read(connection => Sql.Command(connection, null, "SELECT id FROM artifacts").List(r => r.GetString(0)));
        var known = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using (await _locks.AcquireAsync(id, ct).ConfigureAwait(false))
                {
                    await ReconcileLockedAsync(id, ct).ConfigureAwait(false);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.Error($"Repairing {id} at start-up failed.", error);
            }
        }

        if (!Directory.Exists(_paths.Store)) return;
        foreach (var folder in Directory.EnumerateDirectories(_paths.Store))
        {
            var name = Path.GetFileName(folder);
            if (!known.Contains(name)) Log.Warn($"The store folder {name} has no database row; it is left as it is.");
        }
    }

    async Task ReconcileLockedAsync(string id, CancellationToken ct)
    {
        var folder = _paths.ArtifactFolder(id);
        if (Directory.Exists(folder))
        {
            foreach (var leftover in Directory.EnumerateFileSystemEntries(folder, ".tmp-*")) TryDelete(leftover);
        }

        var row = _db.Read(connection => Rows.Artifact(connection, null, id))!;
        var versions = _db.Read(connection => Rows.Versions(connection, null, id));
        var working = _paths.WorkingFolder(id);
        var zips = ExistingZips(id);

        if (row.CurrentVersion > 0 && !zips.Contains(row.CurrentVersion))
        {
            var current = versions.FirstOrDefault(v => v.Version == row.CurrentVersion);
            if (current is not null && Directory.Exists(working) && TryRebuildZip(id, current, working))
            {
                zips.Add(row.CurrentVersion);
                Log.Warn($"Rebuilt the missing zip of {id} v{row.CurrentVersion} from its working folder.");
            }
            else
            {
                var fallback = versions.Where(v => v.Version < row.CurrentVersion && v.Available && zips.Contains(v.Version))
                    .OrderByDescending(v => v.Version).FirstOrDefault();
                await _db.WriteAsync((connection, transaction) =>
                {
                    var keepUpTo = fallback?.Version ?? 0;
                    // The rows of versions the owner removed stay: their numbers are never used again.
                    Sql.Command(connection, transaction,
                            "DELETE FROM versions WHERE artifact_id = @id AND version > @keep AND deleted_at IS NULL")
                        .With("@id", id).With("@keep", keepUpTo).Execute();
                    if (fallback is not null)
                        Sql.Command(connection, transaction,
                                "UPDATE artifacts SET current_version = @v, entry = @entry, size_bytes = @size WHERE id = @id")
                            .With("@v", fallback.Version).With("@entry", fallback.Entry).With("@size", fallback.SizeBytes).With("@id", id)
                            .Execute();
                    else
                        Sql.Command(connection, transaction,
                                "UPDATE artifacts SET current_version = 0, state = 'draft', published_at = NULL, sort_at = created_at WHERE id = @id")
                            .With("@id", id).Execute();
                }, ct).ConfigureAwait(false);
                Log.Warn($"The zip of {id} v{row.CurrentVersion} is missing; the artifact went back to " +
                    (fallback is null ? "a draft." : $"v{fallback.Version}."));
                row = _db.Read(connection => Rows.Artifact(connection, null, id))!;
                versions = _db.Read(connection => Rows.Versions(connection, null, id));
            }
        }

        // A zip of a version the owner removed may have outlived the removal (a file in use, a crash): it goes now.
        var removed = _db.Read(connection => Rows.RemovedByOwner(connection, null, id));
        foreach (var number in zips.ToList())
        {
            var stored = versions.FirstOrDefault(v => v.Version == number);
            if (number > row.CurrentVersion || stored is { Available: false } || removed.Contains(number))
            {
                TryDelete(_paths.VersionZip(id, number));
                zips.Remove(number);
                Log.Warn($"Removed the stray zip v{number} of {id}.");
            }
        }

        var lost = versions.Where(v => v.Available && v.Version != row.CurrentVersion && !zips.Contains(v.Version)).Select(v => v.Version).ToList();
        var hasWorking = Directory.Exists(working);
        var hot = hasWorking;
        if (!hasWorking && row.CurrentVersion == 0)
        {
            Directory.CreateDirectory(working);
            hot = true;
        }

        if (lost.Count > 0 || hot != row.Hot)
        {
            await _db.WriteAsync((connection, transaction) =>
            {
                foreach (var number in lost)
                    Sql.Command(connection, transaction, "UPDATE versions SET size_bytes = -1 WHERE artifact_id = @id AND version = @v")
                        .With("@id", id).With("@v", number).Execute();
                Sql.Command(connection, transaction, "UPDATE artifacts SET hot = @hot WHERE id = @id")
                    .With("@hot", hot ? 1 : 0).With("@id", id).Execute();
            }, ct).ConfigureAwait(false);
        }
    }

    HashSet<int> ExistingZips(string id)
    {
        var result = new HashSet<int>();
        var folder = _paths.VersionsFolder(id);
        if (!Directory.Exists(folder)) return result;
        foreach (var file in Directory.EnumerateFiles(folder, "v*.zip"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0)
                result.Add(number);
        }

        return result;
    }

    bool TryRebuildZip(string id, VersionRow version, string working)
    {
        var folder = _paths.ArtifactFolder(id);
        var snapshot = Path.Combine(folder, $".tmp-v{version.Version:D4}");
        var tempZip = Path.Combine(folder, $".tmp-v{version.Version:D4}.zip");
        try
        {
            var manifest = FileManifest.Snapshot(working, snapshot, CancellationToken.None);
            if (manifest.Hash != version.Sha256) return false;
            VersionArchive.Create(snapshot, manifest, tempZip);
            Directory.CreateDirectory(_paths.VersionsFolder(id));
            File.Move(tempZip, _paths.VersionZip(id, version.Version), overwrite: false);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArtefactusException)
        {
            Log.Warn($"Could not rebuild the zip of {id} v{version.Version}: {error.Message}");
            return false;
        }
        finally
        {
            TryDelete(snapshot);
            TryDelete(tempZip);
        }
    }

    // ---------------------------------------------------------------- watching working folders

    readonly ConcurrentDictionary<string, Timer> _debounce = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, long> _suppressedUntil = new(StringComparer.Ordinal);
    FileSystemWatcher? _watcher;

    void StartWatcher()
    {
        try
        {
            var watcher = new FileSystemWatcher(_paths.Store)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Changed += OnFileEvent;
            watcher.Created += OnFileEvent;
            watcher.Deleted += OnFileEvent;
            watcher.Renamed += OnFileEvent;
            watcher.Error += (_, e) => Log.Warn("The store watcher lost events: " + e.GetException().Message);
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception error) when (error is IOException or ArgumentException or PlatformNotSupportedException)
        {
            Log.Warn("The store folder cannot be watched; live reload of working folders is off: " + error.Message);
        }
    }

    void StopWatcher()
    {
        _watcher?.Dispose();
        _watcher = null;
        foreach (var timer in _debounce.Values) timer.Dispose();
        _debounce.Clear();
    }

    /// <summary>The store itself writes into this working folder now; the watcher stays quiet for a moment.</summary>
    void Suppress(string id) => _suppressedUntil[id] = Environment.TickCount64 + 1500;

    bool IsSuppressed(string id) => _suppressedUntil.TryGetValue(id, out var until) && Environment.TickCount64 < until;

    /// <summary>
    /// Called by the watcher on its own thread: an error here must not get out (it would stop the watcher, and without
    /// a guard of the host, the process).
    /// </summary>
    void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        try
        {
            var relative = Path.GetRelativePath(_paths.Store, e.FullPath);
            var parts = relative.Split(Path.DirectorySeparatorChar, 3);
            if (parts.Length < 3 || !string.Equals(parts[1], "current", StringComparison.OrdinalIgnoreCase)) return;
            if (!TryCanonicalId(parts[0], out var id) || IsSuppressed(id) || Volatile.Read(ref _disposed) != 0) return;
            var timer = _debounce.GetOrAdd(id, key => new Timer(OnDebounced, key, Timeout.Infinite, Timeout.Infinite));
            timer.Change(_options.WatchDebounce, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Stopping.
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Log.Error("A change in the store folder could not be handled.", error);
        }
    }

    /// <summary>Called by a timer on a pool thread; the same rule as for the watcher.</summary>
    void OnDebounced(object? state)
    {
        try
        {
            var id = (string)state!;
            if (Volatile.Read(ref _disposed) != 0 || IsSuppressed(id)) return;
            Raise([new ArtifactChange(ArtifactChangeKind.WorkingFilesChanged, id)]);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Log.Error("A change of working files could not be announced.", error);
        }
    }
}
