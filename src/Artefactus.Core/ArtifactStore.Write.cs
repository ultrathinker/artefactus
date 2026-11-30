using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Artefactus.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Artefactus.Core;

public sealed partial class ArtifactStore
{
    const string DefaultEntry = "index.html";

    static readonly Regex TitleTag = new(@"<title\b[^>]*>(?<t>[^<]*)</title>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // ---------------------------------------------------------------- create

    public Task<CreateResult> CreateAsync(CreateArtifactRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => CreateCoreAsync(request, ct), ct);
    }

    async Task<CreateResult> CreateCoreAsync(CreateArtifactRequest request, CancellationToken ct)
    {
        var title = RequireTitle(request.Title);
        var description = Optional(request.Description, StoreLimits.MaxDescription, "description");
        var headline = HeadlineOrNull(request.Headline);
        var project = Optional(request.Project, StoreLimits.MaxProject, "project");
        var category = Optional(request.Category, StoreLimits.MaxCategory, "category");
        var author = Optional(request.Author, StoreLimits.MaxAuthor, "author");
        var tags = NormalizeTags(request.Tags ?? []);
        var explicitEntry = request.Entry is null ? null : NormalizeEntry(request.Entry);
        var entry = explicitEntry ?? DefaultEntry;
        var files = request.Files is { Count: > 0 } ? PrepareFiles(request.Files) : null;
        if (files is not null) entry = ChooseInlineEntry(files, explicitEntry);

        string id;
        string? createHash = null;
        if (request.Id is not null)
        {
            if (!TryCanonicalId(request.Id, out id))
                throw ArtefactusException.Invalid($"'{request.Id}' is not a valid id.",
                    "Pass a 26-character ULID (Crockford base32, no I, L, O or U), or omit id.");
            createHash = CreateHash(title, description, project, category, tags, entry, request.Source, files, headline);
        }
        else
        {
            id = Ulid.New(_clock.UtcNow).ToString();
        }

        var events = new List<ArtifactChange>();
        try
        {
            using (await _locks.AcquireAsync(id, ct).ConfigureAwait(false))
            {
                return await CreateLockedAsync(id, createHash, title, description, headline, project, category, author, tags, entry,
                    files, request.Source, events, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            Raise(events);
        }
    }

    async Task<CreateResult> CreateLockedAsync(string id, string? createHash, string title, string? description, string? headline,
        string? project, string? category, string? author, IReadOnlyList<string> tags, string entry, List<PreparedFile>? files,
        ArtifactSource source, List<ArtifactChange> events, CancellationToken ct)
    {
        var existing = _db.Read(connection => Rows.Artifact(connection, null, id));
        if (existing is not null)
        {
            if (createHash is not null && existing.CreateHash == createHash)
            {
                if (existing.Deleted)
                    throw new ArtefactusException(ArtefactusException.InTrash,
                        $"The artifact '{id}' was created by this call before, but the owner has moved it to the trash.",
                        "Create a new artifact with a different id (or without id) if it is still needed.");
                return new CreateResult(id, existing.Summary.State, _paths.WorkingFolder(id), existing.CurrentVersion, []);
            }
            throw new ArtefactusException(ArtefactusException.Conflict,
                $"The id '{id}' already belongs to another artifact with different content.",
                "Omit id, or generate a new ULID; to change that artifact use update_artifact.");
        }

        var folder = _paths.ArtifactFolder(id);
        if (Directory.Exists(folder))
            throw new ArtefactusException(ArtefactusException.Conflict, $"A folder for the id '{id}' already exists in the store.",
                "Omit id, or generate a new ULID.");

        var working = _paths.WorkingFolder(id);
        bool categoryCreated;
        try
        {
            Directory.CreateDirectory(working);
            Suppress(id);
            if (files is not null) WriteWorkingFiles(working, files);

            var now = Now();
            categoryCreated = await _db.WriteAsync((connection, transaction) =>
            {
                var created = false;
                var categoryId = category is { Length: > 0 } ? FindOrCreateCategory(connection, transaction, category, now, ref created) : null;
                Sql.Command(connection, transaction, """
                        INSERT INTO artifacts(id, title, description, project, category_id, author, source, state, entry,
                          current_version, created_at, updated_at, sort_at, touched_at, hot, size_bytes, create_hash, headline)
                        VALUES(@id, @title, @description, @project, @category, @author, @source, 'draft', @entry,
                          0, @now, @now, @now, @now, 1, @size, @hash, @headline)
                        """)
                    .With("@id", id).With("@title", title).With("@description", NullIfEmpty(description))
                    .With("@project", NullIfEmpty(project)).With("@category", categoryId).With("@author", NullIfEmpty(author))
                    .With("@source", Rows.SourceWord(source)).With("@entry", entry).With("@now", now)
                    .With("@size", files?.Sum(f => (long)f.Bytes.Length) ?? 0L).With("@hash", createHash)
                    .With("@headline", headline)
                    .Execute();
                InsertTags(connection, transaction, id, tags);
                return created;
            }, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not SimulatedCrashException)
        {
            // Nothing points to the new folder yet: take it away so that a retry with the same id works.
            TryDelete(folder);
            throw;
        }

        events.Add(new ArtifactChange(ArtifactChangeKind.DraftCreated, id));
        if (categoryCreated) events.Add(new ArtifactChange(ArtifactChangeKind.CategoriesChanged, null));

        if (files is null) return new CreateResult(id, ArtifactState.Draft, working, 0, []);
        var published = await PublishLockedAsync(id, null, NullIfEmpty(author), null, events, ct).ConfigureAwait(false);
        return new CreateResult(id, ArtifactState.Published, working, published.Version, published.Warnings);
    }

    static string ChooseInlineEntry(IReadOnlyList<PreparedFile> files, string? explicitEntry)
    {
        var wanted = explicitEntry ?? DefaultEntry;
        var match = files.FirstOrDefault(f => string.Equals(f.Path, wanted, StringComparison.OrdinalIgnoreCase));
        if (match is not null) return match.Path;
        var pages = files.Where(f => IsHtml(f.Path)).ToList();
        if (explicitEntry is null && pages.Count == 1) return pages[0].Path;
        throw ArtefactusException.Invalid($"The entry page '{wanted}' is not among the files.",
            pages.Count == 0
                ? "Send an HTML file named index.html (or set entry to the start page)."
                : "Name the start page index.html or set entry to one of: " + string.Join(", ", pages.Take(5).Select(p => p.Path)) + ".");
    }

    static string CreateHash(string title, string? description, string? project, string? category, IReadOnlyList<string> tags,
        string entry, ArtifactSource source, IReadOnlyList<PreparedFile>? files, string? headline)
    {
        var text = new StringBuilder();
        text.Append(title).Append('\u001f').Append(description).Append('\u001f').Append(project).Append('\u001f')
            .Append(category?.ToLowerInvariant()).Append('\u001f').Append(string.Join(',', tags.Order(StringComparer.Ordinal)))
            .Append('\u001f').Append(entry.ToLowerInvariant()).Append('\u001f').Append(Rows.SourceWord(source));
        foreach (var file in (files ?? []).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
            text.Append('\u001f').Append(file.Path.ToLowerInvariant()).Append(':').Append(Hashing.Sha256Hex(file.Bytes));
        // Only when there is one, so that the hash of an artifact made before headlines existed stays what it was.
        if (headline is not null) text.Append('\n').Append("headline=").Append(headline);
        return Hashing.Sha256Hex(text.ToString());
    }

    // ---------------------------------------------------------------- publish

    public Task<PublishResult> PublishAsync(string id, string? note = null, string? author = null, CancellationToken ct = default) =>
        Task.Run(async () =>
        {
            var key = RequireId(id);
            var cleanNote = Optional(note, StoreLimits.MaxNote, "note");
            var cleanAuthor = Optional(author, StoreLimits.MaxAuthor, "author");
            var events = new List<ArtifactChange>();
            try
            {
                using (await _locks.AcquireAsync(key, ct).ConfigureAwait(false))
                {
                    return await PublishLockedAsync(key, NullIfEmpty(cleanNote), NullIfEmpty(cleanAuthor), null, events, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                Raise(events);
            }
        }, ct);

    /// <summary>
    /// Publishes the working folder as the next version. The order makes a crash at any point recoverable: (a) snapshot of
    /// the working folder into .tmp-vNNNN (b) zip of the snapshot into .tmp-vNNNN.zip (c) move to versions/vNNNN.zip
    /// (d) database transaction (e) removal of the snapshot. <see cref="ReconcileAsync"/> repairs the rest at the next start.
    /// <paramref name="newEntry"/> is a start page the caller asked for: it must exist, and it reaches the database only in
    /// the transaction of the new version, so a failed publication leaves the artifact's entry as it was.
    /// </summary>
    async Task<PublishResult> PublishLockedAsync(string id, string? note, string? author, string? newEntry, List<ArtifactChange> events,
        CancellationToken ct)
    {
        var row = RequireLive(LoadRow(id));
        var warnings = new List<string>();
        if (!row.Hot)
        {
            warnings.Add($"Nothing changed since v{row.CurrentVersion} (the artifact is archived); no new version was made.");
            return new PublishResult(id, row.CurrentVersion, warnings);
        }

        var working = _paths.WorkingFolder(id);
        Directory.CreateDirectory(working);
        var (next, current) = _db.Read(connection =>
        {
            var number = (int)Sql.Command(connection, null, "SELECT coalesce(max(version), 0) + 1 FROM versions WHERE artifact_id = @id")
                .With("@id", id).Number();
            return (number, row.CurrentVersion > 0 ? Rows.Version(connection, null, id, row.CurrentVersion) : null);
        });

        var folder = _paths.ArtifactFolder(id);
        var snapshot = Path.Combine(folder, $".tmp-v{next:D4}");
        var tempZip = Path.Combine(folder, $".tmp-v{next:D4}.zip");
        var zipPath = _paths.VersionZip(id, next);
        var moved = false;
        var committed = false;
        try
        {
            TryDelete(snapshot);
            TryDelete(tempZip);
            var manifest = FileManifest.Snapshot(working, snapshot, ct);
            Hooks.Step?.Invoke("snapshot");
            if (manifest.Files.Count == 0)
                throw ArtefactusException.Invalid("The working folder is empty; there is nothing to publish.",
                    $"Write {newEntry ?? row.Summary.Entry} into {working} first, then publish.");

            var entry = newEntry is null
                ? ResolveEntry(manifest, row.Summary.Entry, working, warnings)
                : manifest.Find(newEntry) ?? throw ArtefactusException.Invalid($"The new start page {newEntry} is not in the artifact.",
                    $"Send {newEntry} in files together with entry, or choose an existing page (get_artifact lists the files).");
            if (current is { Available: true } && current.Sha256 == manifest.Hash &&
                string.Equals(current.Entry, entry, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(snapshot);
                if (!string.Equals(row.Summary.Entry, current.Entry, StringComparison.Ordinal))
                    await _db.WriteAsync((connection, transaction) =>
                        Sql.Command(connection, transaction, "UPDATE artifacts SET entry = @entry WHERE id = @id")
                            .With("@entry", current.Entry).With("@id", id).Execute(), ct).ConfigureAwait(false);
                warnings.Add($"Nothing changed since v{current.Version}; no new version was made.");
                return new PublishResult(id, current.Version, warnings);
            }

            warnings.AddRange(PublishChecks.Run(snapshot, manifest, entry));

            VersionArchive.Create(snapshot, manifest, tempZip);
            Hooks.Step?.Invoke("zip");

            Directory.CreateDirectory(_paths.VersionsFolder(id));
            File.Move(tempZip, zipPath, overwrite: true);
            moved = true;
            Hooks.Step?.Invoke("move");

            var now = Now();
            var versionAuthor = author ?? row.Summary.Author;
            await _db.WriteAsync((connection, transaction) =>
            {
                Sql.Command(connection, transaction, """
                        INSERT INTO versions(artifact_id, version, created_at, note, author, size_bytes, sha256, entry, file_count)
                        VALUES(@id, @version, @now, @note, @author, @size, @sha, @entry, @count)
                        """)
                    .With("@id", id).With("@version", next).With("@now", now).With("@note", note).With("@author", versionAuthor)
                    .With("@size", manifest.TotalBytes).With("@sha", manifest.Hash).With("@entry", entry)
                    .With("@count", manifest.Files.Count).Execute();
                Sql.Command(connection, transaction, """
                        UPDATE artifacts SET state = 'published', current_version = @version, entry = @entry, published_at = @now,
                          sort_at = @now, updated_at = @now, touched_at = @now, seen = 0, hot = 1, size_bytes = @size,
                          author = coalesce(author, @author)
                        WHERE id = @id
                        """)
                    .With("@id", id).With("@version", next).With("@entry", entry).With("@now", now)
                    .With("@size", manifest.TotalBytes).With("@author", author).Execute();
            }, ct).ConfigureAwait(false);
            committed = true;
            Hooks.Step?.Invoke("commit");

            TryDelete(snapshot);
            events.Add(new ArtifactChange(ArtifactChangeKind.Published, id, next));
            ScheduleRetention(id);
            return new PublishResult(id, next, warnings);
        }
        catch (Exception error) when (error is not SimulatedCrashException)
        {
            if (!committed)
            {
                TryDelete(snapshot);
                TryDelete(tempZip);
                if (moved) TryDelete(zipPath);
            }

            throw;
        }
    }

    static string ResolveEntry(FileManifest manifest, string entry, string working, List<string> warnings)
    {
        var found = manifest.Find(entry);
        if (found is not null) return found;
        var atRoot = manifest.Files.Where(f => !f.Path.Contains('/') && IsHtml(f.Path)).ToList();
        var pages = atRoot.Count > 0 ? atRoot : manifest.Files.Where(f => IsHtml(f.Path)).ToList();
        if (pages.Count == 1)
        {
            warnings.Add($"{entry} is missing, so {pages[0].Path} is the start page now; name it {DefaultEntry} next time.");
            return pages[0].Path;
        }

        throw ArtefactusException.Invalid($"The start page {entry} is missing in the working folder.",
            pages.Count == 0
                ? $"Write {entry} into {working}, then publish again."
                : $"Write {entry}, or set entry (update_artifact) to one of: {string.Join(", ", pages.Take(5).Select(p => p.Path))}.");
    }

    // ---------------------------------------------------------------- edit and update

    public Task<string> OpenForEditAsync(string id, CancellationToken ct = default) => Task.Run(async () =>
    {
        var key = RequireId(id);
        var events = new List<ArtifactChange>();
        using (await _locks.AcquireAsync(key, ct).ConfigureAwait(false))
        {
            var row = RequireLive(LoadRow(key));
            if (!row.Hot) await UnarchiveLockedAsync(row, events, ct).ConfigureAwait(false);
            else
                await _db.WriteAsync((connection, transaction) =>
                    Sql.Command(connection, transaction, "UPDATE artifacts SET touched_at = @now WHERE id = @id")
                        .With("@now", Now()).With("@id", key).Execute(), ct).ConfigureAwait(false);
            Directory.CreateDirectory(_paths.WorkingFolder(key));
        }

        Raise(events);
        return _paths.WorkingFolder(key);
    }, ct);

    public Task<PublishResult> UpdateAsync(UpdateArtifactRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => UpdateCoreAsync(request, ct), ct);
    }

    async Task<PublishResult> UpdateCoreAsync(UpdateArtifactRequest request, CancellationToken ct)
    {
        var id = RequireId(request.Id);
        var title = request.Title is null ? null : RequireTitle(request.Title);
        var description = Optional(request.Description, StoreLimits.MaxDescription, "description");
        // Null leaves the big word as it is, an empty one takes it away (the card then takes a word from the title).
        var headline = request.Headline is null ? null : HeadlineOrNull(request.Headline) ?? string.Empty;
        var project = Optional(request.Project, StoreLimits.MaxProject, "project");
        var category = Optional(request.Category, StoreLimits.MaxCategory, "category");
        var note = Optional(request.Note, StoreLimits.MaxNote, "note");
        var author = Optional(request.Author, StoreLimits.MaxAuthor, "author");
        var tags = request.Tags is null ? null : NormalizeTags(request.Tags);
        var entry = request.Entry is null ? null : NormalizeEntry(request.Entry);
        var files = request.Files is null ? null : PrepareFiles(request.Files);
        if (files is { Count: 0 } && request.ReplaceAll)
            throw ArtefactusException.Invalid("replace_all with no files would empty the artifact.", "Send the complete set of files.");

        var events = new List<ArtifactChange>();
        try
        {
            using (await _locks.AcquireAsync(id, ct).ConfigureAwait(false))
            {
                var row = RequireLive(LoadRow(id));
                if (title is not null || description is not null || headline is not null || project is not null || category is not null ||
                    tags is not null)
                {
                    var categoryCreated = await _db.WriteAsync((connection, transaction) =>
                    {
                        var created = false;
                        var sets = new List<string> { "updated_at = @now" };
                        using var command = Sql.Command(connection, transaction, string.Empty);
                        command.With("@now", Now()).With("@id", id);
                        if (title is not null) Set(sets, command, "title", title);
                        if (description is not null) Set(sets, command, "description", NullIfEmpty(description));
                        if (headline is not null) Set(sets, command, "headline", NullIfEmpty(headline));
                        if (project is not null) Set(sets, command, "project", NullIfEmpty(project));
                        if (category is not null)
                            Set(sets, command, "category_id",
                                category.Length == 0 ? null : FindOrCreateCategory(connection, transaction, category, Now(), ref created));
                        command.CommandText = $"UPDATE artifacts SET {string.Join(", ", sets)} WHERE id = @id";
                        command.ExecuteNonQuery();
                        if (tags is not null)
                        {
                            Sql.Command(connection, transaction, "DELETE FROM artifact_tags WHERE artifact_id = @id").With("@id", id).Execute();
                            InsertTags(connection, transaction, id, tags);
                        }

                        return created;
                    }, ct).ConfigureAwait(false);
                    events.Add(new ArtifactChange(ArtifactChangeKind.MetadataChanged, id, row.CurrentVersion));
                    if (categoryCreated) events.Add(new ArtifactChange(ArtifactChangeKind.CategoriesChanged, null));
                }

                var entryChanged = entry is not null && !string.Equals(entry, row.Summary.Entry, StringComparison.Ordinal);
                if (files is null && !entryChanged) return new PublishResult(id, row.CurrentVersion, []);

                if (!row.Hot) await UnarchiveLockedAsync(row, events, ct).ConfigureAwait(false);
                var working = _paths.WorkingFolder(id);
                Directory.CreateDirectory(working);
                if (files is not null)
                {
                    Suppress(id);
                    if (request.ReplaceAll) ClearWorkingFolder(working);
                    WriteWorkingFiles(working, files);
                    events.Add(new ArtifactChange(ArtifactChangeKind.WorkingFilesChanged, id));
                }

                return await PublishLockedAsync(id, NullIfEmpty(note), NullIfEmpty(author), entryChanged ? entry : null, events, ct)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            Raise(events);
        }
    }

    static void Set(List<string> sets, SqliteCommand command, string column, object? value)
    {
        sets.Add($"{column} = @{column}");
        command.Parameters.AddWithValue("@" + column, value ?? DBNull.Value);
    }

    // ---------------------------------------------------------------- import

    public Task<PublishResult> ImportAsync(string sourcePath, CreateArtifactRequest metadata, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return Task.Run(() => ImportCoreAsync(sourcePath, metadata, ct), ct);
    }

    async Task<PublishResult> ImportCoreAsync(string sourcePath, CreateArtifactRequest metadata, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) throw ArtefactusException.Invalid("The path to import is empty.", "Pass a full path.");
        string full;
        try
        {
            full = Path.GetFullPath(sourcePath.Trim().Trim('"'));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw ArtefactusException.Invalid($"'{sourcePath}' is not a valid path.", "Pass a full path of an .html file or a folder.");
        }

        if (!Path.IsPathFullyQualified(sourcePath.Trim().Trim('"')))
            throw ArtefactusException.Invalid($"'{sourcePath}' is not a full path.", "Pass a full path like D:\\reports\\page.html.");
        if (string.Equals(full, _paths.Root, StringComparison.OrdinalIgnoreCase) || PathRules.IsStrictlyInside(_paths.Root, full))
            throw ArtefactusException.Invalid("The path is inside the Artefactus data folder.", "Import files from outside the data folder.");

        var warnings = new List<string>();
        var plan = PlanImport(full, metadata.Entry, warnings);
        var title = !string.IsNullOrWhiteSpace(metadata.Title) ? RequireTitle(metadata.Title) : plan.Title;
        var description = Optional(metadata.Description, StoreLimits.MaxDescription, "description");
        var headline = HeadlineOrNull(metadata.Headline);
        var project = Optional(metadata.Project, StoreLimits.MaxProject, "project");
        var category = Optional(metadata.Category, StoreLimits.MaxCategory, "category");
        var author = Optional(metadata.Author, StoreLimits.MaxAuthor, "author");
        var tags = NormalizeTags(metadata.Tags ?? []);
        var source = metadata.Source == ArtifactSource.Mcp ? ArtifactSource.Import : metadata.Source;

        string id;
        if (metadata.Id is not null)
        {
            if (!TryCanonicalId(metadata.Id, out id)) throw ArtefactusException.Invalid($"'{metadata.Id}' is not a valid id.", "Omit id.");
        }
        else
        {
            id = Ulid.New(_clock.UtcNow).ToString();
        }

        var events = new List<ArtifactChange>();
        try
        {
            using (await _locks.AcquireAsync(id, ct).ConfigureAwait(false))
            {
                if (_db.Read(connection => Rows.Artifact(connection, null, id)) is not null || Directory.Exists(_paths.ArtifactFolder(id)))
                    throw new ArtefactusException(ArtefactusException.Conflict, $"The id '{id}' is already used.", "Omit id.");

                var working = _paths.WorkingFolder(id);
                var inserted = false;
                try
                {
                    Directory.CreateDirectory(working);
                    Suppress(id);
                    long size = 0;
                    foreach (var (sourceFile, relative) in plan.Files)
                    {
                        ct.ThrowIfCancellationRequested();
                        var target = PathRules.Resolve(working, relative)
                            ?? throw ArtefactusException.Invalid($"The path '{relative}' is too long for the store.", "Shorten the names.");
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        using (var input = FileManifest.OpenShared(sourceFile))
                        using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            input.CopyTo(output);
                            size += output.Length;
                        }
                    }

                    var now = Now();
                    var categoryCreated = await _db.WriteAsync((connection, transaction) =>
                    {
                        var created = false;
                        var categoryId = category is { Length: > 0 } ? FindOrCreateCategory(connection, transaction, category, now, ref created) : null;
                        Sql.Command(connection, transaction, """
                                INSERT INTO artifacts(id, title, description, project, category_id, author, source, state, entry,
                                  current_version, created_at, updated_at, sort_at, touched_at, hot, size_bytes, headline)
                                VALUES(@id, @title, @description, @project, @category, @author, @source, 'draft', @entry,
                                  0, @now, @now, @now, @now, 1, @size, @headline)
                                """)
                            .With("@id", id).With("@title", title).With("@description", NullIfEmpty(description))
                            .With("@project", NullIfEmpty(project)).With("@category", categoryId).With("@author", NullIfEmpty(author))
                            .With("@source", Rows.SourceWord(source)).With("@entry", plan.Entry).With("@now", now).With("@size", size)
                            .With("@headline", headline)
                            .Execute();
                        InsertTags(connection, transaction, id, tags);
                        return created;
                    }, ct).ConfigureAwait(false);
                    inserted = true;
                    events.Add(new ArtifactChange(ArtifactChangeKind.DraftCreated, id));
                    if (categoryCreated) events.Add(new ArtifactChange(ArtifactChangeKind.CategoriesChanged, null));

                    var result = await PublishLockedAsync(id, "Imported from " + plan.Name, NullIfEmpty(author), null, events, ct)
                        .ConfigureAwait(false);
                    warnings.AddRange(result.Warnings);
                    return result with { Warnings = warnings };
                }
                catch (Exception error) when (error is not SimulatedCrashException)
                {
                    // An import is all or nothing: a half-copied artifact never stays behind.
                    if (inserted)
                    {
                        await _db.WriteAsync((connection, transaction) =>
                        {
                            Sql.Command(connection, transaction, "DELETE FROM artifact_tags WHERE artifact_id = @id").With("@id", id).Execute();
                            Sql.Command(connection, transaction, "DELETE FROM versions WHERE artifact_id = @id").With("@id", id).Execute();
                            Sql.Command(connection, transaction, "DELETE FROM artifacts WHERE id = @id").With("@id", id).Execute();
                        }, CancellationToken.None).ConfigureAwait(false);
                        events.RemoveAll(e => e.Id == id);
                    }

                    TryDelete(_paths.ArtifactFolder(id));
                    throw;
                }
            }
        }
        finally
        {
            Raise(events);
        }
    }

    sealed record ImportPlan(List<(string Full, string Relative)> Files, string Entry, string Title, string Name);

    static ImportPlan PlanImport(string full, string? requestedEntry, List<string> warnings)
    {
        if (File.Exists(full))
        {
            if (!IsHtml(full))
                throw ArtefactusException.Invalid($"'{Path.GetFileName(full)}' is not an HTML file.", "Import an .html file or a folder.");
            var name = Path.GetFileName(full);
            var relative = PathRules.TryNormalize(name, out var normalized, out _) ? normalized : DefaultEntry;
            if (new FileInfo(full).Length > StoreLimits.MaxArtifactBytes)
                throw new ArtefactusException(ArtefactusException.TooLarge, "The file is larger than the artifact limit.");
            return new ImportPlan([(full, relative)], relative, TitleOf(full) ?? ClipTitle(Path.GetFileNameWithoutExtension(full)), name);
        }

        if (!Directory.Exists(full))
            throw new ArtefactusException(ArtefactusException.NotFound, $"Nothing exists at '{full}'.", "Check the path.");

        var files = new List<(string Full, string Relative)>();
        long total = 0;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(full));
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                var relativeRaw = Path.GetRelativePath(full, entry.FullName).Replace('\\', '/');
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    warnings.Add($"Skipped the link {relativeRaw}.");
                    continue;
                }

                if (entry is DirectoryInfo sub)
                {
                    if (sub.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)) continue;
                    pending.Push(sub);
                    continue;
                }

                if (PathRules.IsShellFile(entry.Name)) continue;
                if (!PathRules.TryNormalize(relativeRaw, out var relative, out var error))
                {
                    warnings.Add($"Skipped {relativeRaw}: {error}");
                    continue;
                }

                if (files.Count >= StoreLimits.MaxFiles)
                    throw new ArtefactusException(ArtefactusException.TooLarge, $"The folder has more than {StoreLimits.MaxFiles} files.",
                        "Import a smaller folder.");
                total += ((FileInfo)entry).Length;
                if (total > StoreLimits.MaxArtifactBytes)
                    throw new ArtefactusException(ArtefactusException.TooLarge,
                        $"The folder is larger than {StoreLimits.MaxArtifactBytes / (1024 * 1024)} MB.", "Import a smaller folder.");
                files.Add((entry.FullName, relative));
            }
        }

        string? start = null;
        if (requestedEntry is not null)
        {
            var wanted = NormalizeEntry(requestedEntry);
            start = files.FirstOrDefault(f => string.Equals(f.Relative, wanted, StringComparison.OrdinalIgnoreCase)).Relative
                ?? throw ArtefactusException.Invalid($"The folder has no '{wanted}'.", "Pass an entry that exists in the folder.");
        }

        start ??= files.FirstOrDefault(f => string.Equals(f.Relative, DefaultEntry, StringComparison.OrdinalIgnoreCase)).Relative;
        start ??= files.Where(f => !f.Relative.Contains('/') && IsHtml(f.Relative)).Select(f => f.Relative)
            .Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        start ??= files.Where(f => IsHtml(f.Relative)).Select(f => f.Relative).Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (start is null) throw ArtefactusException.Invalid("The folder has no .html file.", "Import a folder with an index.html.");

        var startFull = files.First(f => f.Relative == start).Full;
        var folderName = new DirectoryInfo(full).Name;
        return new ImportPlan(files, start, TitleOf(startFull) ?? ClipTitle(folderName), folderName);
    }

    static string? TitleOf(string htmlPath)
    {
        try
        {
            using var stream = FileManifest.OpenShared(htmlPath);
            var length = (int)Math.Min(stream.Length, 512 * 1024);
            var buffer = new byte[length];
            stream.ReadExactly(buffer, 0, length);
            var match = TitleTag.Match(Encoding.UTF8.GetString(buffer));
            if (!match.Success) return null;
            var title = WebUtility.HtmlDecode(match.Groups["t"].Value).Trim();
            title = Regex.Replace(title, @"\s+", " ");
            return title.Length == 0 ? null : ClipTitle(title);
        }
        catch (IOException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- validation and files

    /// <summary>A title cut to the limit, without a dangling space at the cut.</summary>
    static string ClipTitle(string title) => title.Length > StoreLimits.MaxTitle ? title[..StoreLimits.MaxTitle].TrimEnd() : title;

    static bool IsHtml(string path) =>
        path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase);

    static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    /// <summary>The big word of the card when the author gave one (checked against what a card shows), else null.</summary>
    static string? HeadlineOrNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : CardCopy.Headline(value);

    static string RequireTitle(string? title)
    {
        var clean = title?.Trim() ?? string.Empty;
        if (clean.Length == 0) throw ArtefactusException.Invalid("The title is empty.", "Give the artifact a short title.");
        if (clean.Length > StoreLimits.MaxTitle)
            throw ArtefactusException.Invalid($"The title is longer than {StoreLimits.MaxTitle} characters.", "Shorten it; put details in description.");
        return clean;
    }

    /// <summary>Trims an optional text field: null stays null (no change), an empty string means "clear".</summary>
    static string? Optional(string? value, int max, string field)
    {
        if (value is null) return null;
        var clean = value.Trim();
        if (clean.Length > max) throw ArtefactusException.Invalid($"'{field}' is longer than {max} characters.", $"Shorten {field}.");
        return clean;
    }

    internal static IReadOnlyList<string> NormalizeTags(IReadOnlyList<string> tags)
    {
        var result = new List<string>();
        foreach (var tag in tags)
        {
            var clean = (tag ?? string.Empty).Trim().ToLowerInvariant();
            if (clean.Length == 0) continue;
            if (clean.Length > StoreLimits.MaxTagLength)
                throw ArtefactusException.Invalid($"The tag '{clean}' is longer than {StoreLimits.MaxTagLength} characters.", "Use short tags.");
            if (!result.Contains(clean, StringComparer.Ordinal)) result.Add(clean);
        }

        if (result.Count > StoreLimits.MaxTags)
            throw ArtefactusException.Invalid($"There are more than {StoreLimits.MaxTags} tags.", "Keep the few tags that matter.");
        return result;
    }

    static string NormalizeEntry(string entry)
    {
        if (!PathRules.TryNormalize(entry, out var normalized, out var error))
            throw ArtefactusException.Invalid("entry: " + error, "Use a relative path like index.html.");
        return normalized;
    }

    static List<PreparedFile> PrepareFiles(IReadOnlyList<ArtifactFile> files)
    {
        if (files.Count > StoreLimits.MaxFiles)
            throw new ArtefactusException(ArtefactusException.TooLarge, $"More than {StoreLimits.MaxFiles} files.", "Send fewer files.");
        var result = new List<PreparedFile>(files.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var file in files)
        {
            if (file is null) throw ArtefactusException.Invalid("A file entry is empty.");
            if (!PathRules.TryNormalize(file.Path, out var path, out var error)) throw ArtefactusException.Invalid(error!, "Fix the file path.");
            if (!seen.Add(path)) throw ArtefactusException.Invalid($"The file '{path}' is listed twice.", "Send every path once.");
            if ((file.Text is null) == (file.Bytes is null))
                throw ArtefactusException.Invalid($"The file '{path}' needs exactly one of text or base64.", "Send text for text files, base64 for binary ones.");
            var bytes = file.Bytes ?? new UTF8Encoding(false).GetBytes(file.Text!);
            total += bytes.Length;
            if (total > StoreLimits.MaxArtifactBytes)
                throw new ArtefactusException(ArtefactusException.TooLarge,
                    $"The files are larger than {StoreLimits.MaxArtifactBytes / (1024 * 1024)} MB.", "Make them smaller.");
            result.Add(new PreparedFile(path, bytes));
        }

        foreach (var file in result)
        {
            var slash = file.Path.LastIndexOf('/');
            while (slash > 0)
            {
                var parent = file.Path[..slash];
                if (seen.Contains(parent))
                    throw ArtefactusException.Invalid($"'{parent}' is both a file and a folder.", "Rename one of them.");
                slash = parent.LastIndexOf('/');
            }
        }

        return result;
    }

    void WriteWorkingFiles(string working, IReadOnlyList<PreparedFile> files)
    {
        foreach (var file in files)
        {
            var target = PathRules.Resolve(working, file.Path)
                ?? throw ArtefactusException.Invalid($"The path '{file.Path}' is too long for the store.", "Use shorter names.");
            if (PathRules.CrossesReparsePoint(working, target))
                throw ArtefactusException.Invalid($"'{file.Path}' goes through a link in the working folder.", "Remove the link first.");
            if (Directory.Exists(target))
                throw ArtefactusException.Invalid($"'{file.Path}' is a folder in the artifact.", "Choose another file name.");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, file.Bytes);
            }
            catch (IOException e)
            {
                throw new ArtefactusException(ArtefactusException.FilesInUse, $"'{file.Path}' could not be written: {e.Message}",
                    "Close programs that hold the file and try again.");
            }
        }
    }

    void ClearWorkingFolder(string working)
    {
        foreach (var entry in new DirectoryInfo(working).EnumerateFileSystemInfos())
        {
            try
            {
                PathRules.DeleteInside(_deletableRoots, entry.FullName);
            }
            catch (IOException e)
            {
                throw new ArtefactusException(ArtefactusException.FilesInUse, $"'{entry.Name}' could not be removed: {e.Message}",
                    "Close programs that hold files of the artifact and try again.");
            }
        }
    }

    static void InsertTags(SqliteConnection connection, SqliteTransaction transaction, string id, IReadOnlyList<string> tags)
    {
        foreach (var tag in tags)
            Sql.Command(connection, transaction, "INSERT OR IGNORE INTO artifact_tags(artifact_id, tag) VALUES(@id, @tag)")
                .With("@id", id).With("@tag", tag).Execute();
    }
}
