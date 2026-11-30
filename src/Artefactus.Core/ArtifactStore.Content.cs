using System.IO.Compression;
using Artefactus.Core.Storage;

namespace Artefactus.Core;

public sealed partial class ArtifactStore
{
    public Task<ContentFile?> OpenContentAsync(string id, int? version, string relativePath, CancellationToken ct = default) =>
        Task.Run(() => OpenCoreAsync(id, version, relativePath, unarchive: true, allowDeleted: false, ct), ct);

    public Task<ContentFile?> ReadFileAsync(string id, int? version, string relativePath, CancellationToken ct = default) =>
        Task.Run(() => OpenCoreAsync(id, version, relativePath, unarchive: false, allowDeleted: true, ct), ct);

    async Task<ContentFile?> OpenCoreAsync(string id, int? version, string? relativePath, bool unarchive, bool allowDeleted,
        CancellationToken ct)
    {
        if (!TryCanonicalId(id, out var key)) return null;
        if (version is <= 0) return null;
        string? relative = null;
        var path = relativePath ?? string.Empty;
        if (path.Length > 0)
        {
            if (path.EndsWith('/')) path += DefaultEntry;
            if (!PathRules.TryNormalize(path, out var normalized, out _)) return null;
            relative = normalized;
        }

        var events = new List<ArtifactChange>();
        ContentFile? result;
        using (await _locks.AcquireAsync(key, ct).ConfigureAwait(false))
        {
            var row = _db.Read(connection => Rows.Artifact(connection, null, key));
            if (row is null || (row.Deleted && !allowDeleted)) return null;
            if (version is { } number)
            {
                var stored = _db.Read(connection => Rows.Version(connection, null, key, number));
                if (stored is not { Available: true }) return null;
                result = OpenFromZip(key, number, relative ?? stored.Entry, immutable: true);
            }
            else
            {
                relative ??= row.Summary.Entry;
                if (row.Hot) result = OpenFromWorking(key, relative);
                else if (unarchive)
                {
                    await UnarchiveLockedAsync(row, events, ct).ConfigureAwait(false);
                    result = OpenFromWorking(key, relative);
                }
                else
                {
                    result = row.CurrentVersion > 0 ? OpenFromZip(key, row.CurrentVersion, relative, immutable: false) : null;
                }
            }
        }

        Raise(events);
        return result;
    }

    ContentFile? OpenFromWorking(string id, string relative)
    {
        var working = _paths.WorkingFolder(id);
        var full = PathRules.Resolve(working, relative);
        if (full is null || !File.Exists(full) || PathRules.CrossesReparsePoint(working, full)) return null;
        try
        {
            var stream = FileManifest.OpenShared(full);
            return new ContentFile(stream, stream.Length, ContentTypes.For(relative), Immutable: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    ContentFile? OpenFromZip(string id, int version, string relative, bool immutable)
    {
        var zipPath = _paths.VersionZip(id, version);
        if (!File.Exists(zipPath)) return null;
        FileStream? file = null;
        ZipArchive? archive = null;
        try
        {
            file = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
            var entry = VersionArchive.FindEntry(archive, relative);
            if (entry is null || entry.FullName.EndsWith('/'))
            {
                archive.Dispose();
                file.Dispose();
                return null;
            }

            return new ContentFile(new ZipEntryStream(file, archive, entry), entry.Length, ContentTypes.For(relative), immutable);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            archive?.Dispose();
            file?.Dispose();
            Log.Warn($"Could not read {Path.GetFileName(zipPath)} of {id}: {e.Message}");
            return null;
        }
    }

    public Task<IReadOnlyList<ArtifactFileInfo>?> ListFilesAsync(string id, int? version = null, CancellationToken ct = default) =>
        Task.Run<IReadOnlyList<ArtifactFileInfo>?>(async () =>
        {
            if (!TryCanonicalId(id, out var key) || version is <= 0) return null;
            using (await _locks.AcquireAsync(key, ct).ConfigureAwait(false))
            {
                var row = _db.Read(connection => Rows.Artifact(connection, null, key));
                if (row is null) return null;
                FileManifest manifest;
                var number = version ?? (row.Hot ? 0 : row.CurrentVersion);
                if (number == 0)
                {
                    manifest = FileManifest.Of(ListWorkingTolerant(_paths.WorkingFolder(key)));
                }
                else
                {
                    var stored = _db.Read(connection => Rows.Version(connection, null, key, number));
                    var zip = _paths.VersionZip(key, number);
                    if (stored is not { Available: true } || !File.Exists(zip)) return null;
                    manifest = FileManifest.OfZip(zip);
                }

                return manifest.Files.Select(f => new ArtifactFileInfo(f.Path, f.Size)).ToList();
            }
        }, ct);

    /// <summary>The files of a working folder for a listing: links and odd names are left out instead of refused.</summary>
    static List<ManifestEntry> ListWorkingTolerant(string working)
    {
        var result = new List<ManifestEntry>();
        if (!Directory.Exists(working)) return result;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(working));
        while (pending.Count > 0 && result.Count <= StoreLimits.MaxFiles * 2)
        {
            foreach (var entry in pending.Pop().EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (entry is DirectoryInfo sub)
                {
                    pending.Push(sub);
                    continue;
                }

                if (PathRules.IsShellFile(entry.Name)) continue;
                if (!PathRules.TryNormalize(Path.GetRelativePath(working, entry.FullName), out var relative, out _)) continue;
                result.Add(new ManifestEntry(relative, ((FileInfo)entry).Length, string.Empty));
            }
        }

        return result;
    }

    // ---------------------------------------------------------------- archive

    /// <summary>
    /// Unpacks the current version zip into the working folder (through a staging folder renamed into place) and marks the
    /// artifact hot. The caller holds the artifact's lock.
    /// </summary>
    async Task UnarchiveLockedAsync(ArtifactRow row, List<ArtifactChange> events, CancellationToken ct)
    {
        var id = row.Id;
        var working = _paths.WorkingFolder(id);
        if (!Directory.Exists(working))
        {
            if (row.CurrentVersion > 0)
            {
                var zip = _paths.VersionZip(id, row.CurrentVersion);
                if (!File.Exists(zip))
                    throw new ArtefactusException(ArtefactusException.NotFound,
                        $"The archived files of '{id}' (v{row.CurrentVersion}) are missing.", "Restart Artefactus to repair the store.");
                var staging = Path.Combine(_paths.ArtifactFolder(id), ".tmp-unarchive-" + Guid.NewGuid().ToString("N"));
                Suppress(id);
                try
                {
                    VersionArchive.Extract(zip, staging);
                    Directory.Move(staging, working);
                }
                catch
                {
                    TryDelete(staging);
                    throw;
                }
            }
            else
            {
                Directory.CreateDirectory(working);
            }
        }

        await _db.WriteAsync((connection, transaction) =>
            Sql.Command(connection, transaction, "UPDATE artifacts SET hot = 1, touched_at = @now WHERE id = @id")
                .With("@now", Now()).With("@id", id).Execute(), ct).ConfigureAwait(false);
        events.Add(new ArtifactChange(ArtifactChangeKind.Unarchived, id, row.CurrentVersion));
    }

    /// <summary>
    /// Drops the working folder of a published artifact whose files equal its current version (the zip keeps them). The
    /// folder is first renamed aside, so a file held open leaves everything as it was. The caller holds the lock.
    /// </summary>
    async Task<bool> TryArchiveLockedAsync(ArtifactRow row, List<ArtifactChange> events, CancellationToken ct)
    {
        if (!row.Hot || row.Summary.State != ArtifactState.Published || row.CurrentVersion == 0) return false;
        var id = row.Id;
        var stored = _db.Read(connection => Rows.Version(connection, null, id, row.CurrentVersion));
        if (stored is not { Available: true } || !File.Exists(_paths.VersionZip(id, row.CurrentVersion))) return false;

        var working = _paths.WorkingFolder(id);
        if (Directory.Exists(working))
        {
            FileManifest manifest;
            try
            {
                manifest = FileManifest.Scan(working, hash: true, ct);
            }
            catch (ArtefactusException)
            {
                return false;
            }

            if (manifest.Hash != stored.Sha256) return false;
            var parked = Path.Combine(_paths.ArtifactFolder(id), ".tmp-archive-" + Guid.NewGuid().ToString("N"));
            Suppress(id);
            try
            {
                Directory.Move(working, parked);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Info($"{id} stays unarchived: its folder is in use ({e.Message}).");
                return false;
            }

            await _db.WriteAsync((connection, transaction) =>
                Sql.Command(connection, transaction, "UPDATE artifacts SET hot = 0 WHERE id = @id").With("@id", id).Execute(), ct)
                .ConfigureAwait(false);
            TryDelete(parked);
        }
        else
        {
            await _db.WriteAsync((connection, transaction) =>
                Sql.Command(connection, transaction, "UPDATE artifacts SET hot = 0 WHERE id = @id").With("@id", id).Execute(), ct)
                .ConfigureAwait(false);
        }

        events.Add(new ArtifactChange(ArtifactChangeKind.Archived, id, row.CurrentVersion));
        return true;
    }
}
