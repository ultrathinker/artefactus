using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Artefactus.Core.Storage;

/// <summary>One file of an artifact: its relative path (forward slashes), size and SHA-256 (empty when not hashed).</summary>
internal sealed record ManifestEntry(string Path, long Size, string Sha256);

/// <summary>
/// The files of a folder in a stable order with a hash over paths, sizes and contents. Two folders with the same manifest
/// hash hold the same artifact; the hash of a version is stored in the database.
/// </summary>
internal sealed class FileManifest
{
    FileManifest(List<ManifestEntry> files)
    {
        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        Files = files;
        TotalBytes = files.Sum(f => f.Size);
        var text = new StringBuilder();
        foreach (var file in files) text.Append(file.Path).Append('\n').Append(file.Size).Append('\n').Append(file.Sha256).Append('\n');
        Hash = Hashing.Sha256Hex(text.ToString());
    }

    public IReadOnlyList<ManifestEntry> Files { get; }

    public long TotalBytes { get; }

    public string Hash { get; }

    public bool Contains(string path) => Files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));

    public string? Find(string path) => Files.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase))?.Path;

    public static FileManifest Of(IEnumerable<ManifestEntry> files) => new(files.ToList());

    /// <summary>
    /// Copies every file of <paramref name="source"/> into <paramref name="target"/> (a new folder) and builds the manifest from
    /// the copies, so the hash describes exactly what was copied even if a writer is still busy in the source. Reparse points,
    /// unsafe names and the limits of an artifact are refused with <see cref="ArtefactusException"/>.
    /// </summary>
    public static FileManifest Snapshot(string source, string target, CancellationToken ct)
    {
        Directory.CreateDirectory(target);
        var files = new List<ManifestEntry>();
        long total = 0;
        foreach (var (full, relative) in Walk(source))
        {
            ct.ThrowIfCancellationRequested();
            if (files.Count >= StoreLimits.MaxFiles)
                throw new ArtefactusException(ArtefactusException.TooLarge, $"The artifact has more than {StoreLimits.MaxFiles} files.",
                    "Remove files that are not needed, or bundle them.");

            var destination = PathRules.Resolve(target, relative)
                ?? throw ArtefactusException.Invalid($"The path '{relative}' is too long.", "Use shorter file and folder names.");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destination)!);
            var (size, sha) = CopyWithHash(full, destination, ct);
            total += size;
            if (total > StoreLimits.MaxArtifactBytes)
                throw new ArtefactusException(ArtefactusException.TooLarge,
                    $"The artifact is larger than {StoreLimits.MaxArtifactBytes / (1024 * 1024)} MB.", "Make the files smaller or remove some.");
            files.Add(new ManifestEntry(relative, size, sha));
        }

        return new FileManifest(files);
    }

    /// <summary>Reads a folder in place: paths and sizes, and contents hashed when <paramref name="hash"/> is true.</summary>
    public static FileManifest Scan(string folder, bool hash, CancellationToken ct = default)
    {
        var files = new List<ManifestEntry>();
        foreach (var (full, relative) in Walk(folder))
        {
            ct.ThrowIfCancellationRequested();
            if (files.Count > StoreLimits.MaxFiles * 2)
                throw new ArtefactusException(ArtefactusException.TooLarge, "The folder has far too many files.");
            var info = new FileInfo(full);
            files.Add(new ManifestEntry(relative, info.Length, hash ? HashFile(full) : string.Empty));
        }

        return new FileManifest(files);
    }

    /// <summary>The files of a version zip, from its directory (no hashing).</summary>
    public static FileManifest OfZip(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var files = new List<ManifestEntry>();
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue;
            if (!PathRules.TryNormalize(entry.FullName, out var path, out _)) continue;
            files.Add(new ManifestEntry(path, entry.Length, string.Empty));
        }

        return new FileManifest(files);
    }

    /// <summary>
    /// Every regular file below <paramref name="root"/> with its normalized relative path. A reparse point or a name the
    /// rules refuse stops the walk with <see cref="ArtefactusException"/>; shell files (Thumbs.db) are skipped.
    /// </summary>
    public static IEnumerable<(string Full, string Relative)> Walk(string root)
    {
        if (!Directory.Exists(root)) yield break;
        var rootFull = System.IO.Path.GetFullPath(root);
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(rootFull));
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                var relativeRaw = System.IO.Path.GetRelativePath(rootFull, entry.FullName);
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw ArtefactusException.Invalid(
                        $"'{relativeRaw.Replace('\\', '/')}' is a symbolic link or junction; artifacts may only hold real files.",
                        "Replace the link with a copy of the files.");

                if (entry is DirectoryInfo sub)
                {
                    pending.Push(sub);
                    continue;
                }

                if (PathRules.IsShellFile(entry.Name)) continue;
                if (!PathRules.TryNormalize(relativeRaw, out var relative, out var error))
                    throw ArtefactusException.Invalid(error!, "Rename the file.");
                yield return (entry.FullName, relative);
            }
        }
    }

    public static string HashFile(string path)
    {
        using var stream = OpenShared(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>Opens a file for reading while writers and deleters may keep their handles.</summary>
    public static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);

    static (long Size, string Sha) CopyWithHash(string source, string destination, CancellationToken ct)
    {
        try
        {
            using var input = OpenShared(source);
            using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[64 * 1024];
            long size = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, read);
                output.Write(buffer, 0, read);
                size += read;
                if (size > StoreLimits.MaxArtifactBytes)
                    throw new ArtefactusException(ArtefactusException.TooLarge,
                        $"The artifact is larger than {StoreLimits.MaxArtifactBytes / (1024 * 1024)} MB.", "Make the files smaller.");
            }

            return (size, Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
        catch (IOException e) when (e is not FileNotFoundException and not DirectoryNotFoundException)
        {
            throw new ArtefactusException(ArtefactusException.FilesInUse,
                $"A file of the artifact could not be read: {e.Message}", "Close the file or finish writing it, then publish again.");
        }
    }
}

/// <summary>Zips and unzips version archives; extraction refuses entries that would leave the target folder.</summary>
internal static class VersionArchive
{
    public static void Create(string snapshotFolder, FileManifest manifest, string zipPath)
    {
        using var stream = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var file in manifest.Files)
        {
            var source = PathRules.Resolve(snapshotFolder, file.Path)!;
            var entry = archive.CreateEntry(file.Path, Compressible(file.Path) ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
            entry.LastWriteTime = File.GetLastWriteTimeUtc(source);
            using var input = FileManifest.OpenShared(source);
            using var output = entry.Open();
            input.CopyTo(output);
        }
    }

    /// <summary>
    /// Extracts every safe entry of the zip into <paramref name="target"/> and returns the manifest of what was written.
    /// Entries with unsafe names (absolute, "..", reserved) are skipped and logged: a zip is never allowed to write outside.
    /// </summary>
    public static FileManifest Extract(string zipPath, string target)
    {
        Directory.CreateDirectory(target);
        var files = new List<ManifestEntry>();
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
            if (!PathRules.TryNormalize(entry.FullName, out var relative, out var error))
            {
                Log.Warn($"Skipped an unsafe zip entry in {System.IO.Path.GetFileName(zipPath)}: {error}");
                continue;
            }

            var destination = PathRules.Resolve(target, relative);
            if (destination is null || PathRules.CrossesReparsePoint(target, destination))
            {
                Log.Warn($"Skipped a zip entry that leaves the folder in {System.IO.Path.GetFileName(zipPath)}.");
                continue;
            }

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destination)!);
            using (var input = entry.Open())
            using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
            }

            files.Add(new ManifestEntry(relative, entry.Length, string.Empty));
        }

        return FileManifest.Of(files);
    }

    /// <summary>Finds an entry by its relative path; exact first, then ignoring case like the Windows file system does.</summary>
    public static ZipArchiveEntry? FindEntry(ZipArchive archive, string relative)
    {
        ZipArchiveEntry? loose = null;
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (string.Equals(name, relative, StringComparison.Ordinal)) return entry;
            if (loose is null && string.Equals(name, relative, StringComparison.OrdinalIgnoreCase)) loose = entry;
        }

        return loose;
    }

    static bool Compressible(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".avif" or ".woff" or ".woff2" or ".mp4" or ".webm" or ".mp3" or ".ogg"
            or ".zip" or ".pdf" => false,
        _ => true,
    };
}

/// <summary>A read stream over one zip entry that owns the archive and its file.</summary>
internal sealed class ZipEntryStream : Stream
{
    readonly Stream _inner;
    readonly ZipArchive _archive;
    readonly FileStream _file;
    long _position;

    public ZipEntryStream(FileStream file, ZipArchive archive, ZipArchiveEntry entry)
    {
        _file = file;
        _archive = archive;
        _inner = entry.Open();
        Length = entry.Length;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length { get; }

    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = _inner.Read(buffer, offset, count);
        _position += read;
        return read;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        _position += read;
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
            _archive.Dispose();
            _file.Dispose();
        }

        base.Dispose(disposing);
    }
}
