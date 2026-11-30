using Artefactus.Core.Storage;

namespace Artefactus.Core;

public sealed partial class ArtifactStore
{
    // ---------------------------------------------------------------- the owner removes a version

    public Task DeleteVersionAsync(string id, int version, CancellationToken ct = default) => Task.Run(async () =>
    {
        var key = RequireId(id);
        var events = new List<ArtifactChange>();
        try
        {
            using (await _locks.AcquireAsync(key, ct).ConfigureAwait(false))
            {
                await DeleteVersionLockedAsync(key, version, events, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            Raise(events);
        }
    }, ct);

    /// <summary>
    /// The row of the version stays, marked as removed, so that its number is never given to another version (the pages of
    /// a version are served as unchanging, a browser may keep them). An older version: the mark, then its zip and its
    /// thumbnails. The current version: the newest version still stored becomes the current one again - its files go into
    /// the working folder (unless that holds changes nobody published: those stay), the artifact takes its place in the
    /// feed back - and only then the zip goes. The caller holds the artifact's lock.
    /// </summary>
    async Task DeleteVersionLockedAsync(string id, int version, List<ArtifactChange> events, CancellationToken ct)
    {
        var row = RequireLive(LoadRow(id));
        var versions = _db.Read(connection => Rows.Versions(connection, null, id));
        if (versions.All(v => v.Version != version))
            throw new ArtefactusException(ArtefactusException.NotFound, $"The artifact '{id}' has no version {version}.",
                "The version picker lists the versions it has.");

        if (version != row.CurrentVersion)
        {
            var now = Now();
            await _db.WriteAsync((connection, transaction) => MarkVersionRemoved(connection, transaction, id, version, now), ct)
                .ConfigureAwait(false);
            TryDelete(_paths.VersionZip(id, version));
            DeleteThumbnails(id, version);
            events.Add(new ArtifactChange(ArtifactChangeKind.VersionDeleted, id, version));
            Log.Info($"The owner removed v{version} of {id}.");
            return;
        }

        var previous = versions
            .Where(v => v.Version != version && v.Available && File.Exists(_paths.VersionZip(id, v.Version)))
            .OrderByDescending(v => v.Version).FirstOrDefault()
            ?? throw ArtefactusException.Invalid($"v{version} is the only stored version of the artifact.",
                "Move the artifact itself to the trash instead.");

        var folder = _paths.ArtifactFolder(id);
        var working = _paths.WorkingFolder(id);
        string? parked = null;
        if (row.Hot && Directory.Exists(working) && WorkingFolderShows(working, versions.First(v => v.Version == version), ct))
        {
            var staging = Path.Combine(folder, ".tmp-back-" + Guid.NewGuid().ToString("N"));
            parked = Path.Combine(folder, ".tmp-removed-" + Guid.NewGuid().ToString("N"));
            Suppress(id);
            try
            {
                VersionArchive.Extract(_paths.VersionZip(id, previous.Version), staging);
                Directory.Move(working, parked);
                try
                {
                    Directory.Move(staging, working);
                }
                catch
                {
                    Directory.Move(parked, working);
                    throw;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                TryDelete(staging);
                throw new ArtefactusException(ArtefactusException.FilesInUse,
                    $"The files of the artifact are in use ({error.Message}).", "Close the program that has them open and try again.");
            }
        }

        try
        {
            var now = Now();
            await _db.WriteAsync((connection, transaction) =>
            {
                MarkVersionRemoved(connection, transaction, id, version, now);
                Sql.Command(connection, transaction, """
                        UPDATE artifacts SET current_version = @version, entry = @entry, size_bytes = @size, published_at = @at,
                          sort_at = @at, updated_at = @now
                        WHERE id = @id
                        """)
                    .With("@version", previous.Version).With("@entry", previous.Entry).With("@size", previous.SizeBytes)
                    .With("@at", previous.CreatedAt).With("@now", now).With("@id", id).Execute();
            }, ct).ConfigureAwait(false);
        }
        catch when (parked is not null)
        {
            // Nothing was removed yet: the working folder goes back to what it was.
            PutBack(id, working, parked);
            throw;
        }

        if (parked is not null) TryDelete(parked);
        TryDelete(_paths.VersionZip(id, version));
        DeleteThumbnails(id, version);
        events.Add(new ArtifactChange(ArtifactChangeKind.VersionDeleted, id, version));
        Log.Info($"The owner removed v{version} of {id}; v{previous.Version} is the current version again.");
    }

    public Task<int> DeleteOldVersionsAsync(string id, CancellationToken ct = default) => Task.Run(async () =>
    {
        var key = RequireId(id);
        var events = new List<ArtifactChange>();
        try
        {
            using (await _locks.AcquireAsync(key, ct).ConfigureAwait(false))
            {
                var row = RequireLive(LoadRow(key));
                var old = _db.Read(connection => Rows.Versions(connection, null, key))
                    .Where(v => v.Version != row.CurrentVersion).Select(v => v.Version).ToList();
                if (old.Count == 0) return 0;

                // The rows first, all in one step; then the files. The current version and the working folder are not touched.
                var now = Now();
                await _db.WriteAsync((connection, transaction) =>
                {
                    foreach (var number in old) MarkVersionRemoved(connection, transaction, key, number, now);
                }, ct).ConfigureAwait(false);
                foreach (var number in old)
                {
                    TryDelete(_paths.VersionZip(key, number));
                    DeleteThumbnails(key, number);
                    events.Add(new ArtifactChange(ArtifactChangeKind.VersionDeleted, key, number));
                }

                Log.Info($"The owner removed the {old.Count} old version(s) of {key}; v{row.CurrentVersion} stays.");
                return old.Count;
            }
        }
        finally
        {
            Raise(events);
        }
    }, ct);

    static void MarkVersionRemoved(Microsoft.Data.Sqlite.SqliteConnection connection, Microsoft.Data.Sqlite.SqliteTransaction transaction,
        string id, int version, string now) =>
        Sql.Command(connection, transaction,
                "UPDATE versions SET deleted_at = @now, size_bytes = -1 WHERE artifact_id = @id AND version = @version")
            .With("@now", now).With("@id", id).With("@version", version).Execute();

    /// <summary>True when the working folder holds exactly the files of that version (nothing unpublished in it).</summary>
    static bool WorkingFolderShows(string working, VersionRow version, CancellationToken ct)
    {
        try
        {
            return FileManifest.Scan(working, hash: true, ct).Hash == version.Sha256;
        }
        catch (Exception error) when (error is ArtefactusException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    void PutBack(string id, string working, string parked)
    {
        var aside = Path.Combine(_paths.ArtifactFolder(id), ".tmp-undo-" + Guid.NewGuid().ToString("N"));
        try
        {
            Suppress(id);
            Directory.Move(working, aside);
            Directory.Move(parked, working);
            TryDelete(aside);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error($"The working folder of {id} could not be put back after a failed removal of a version.", error);
        }
    }
}
