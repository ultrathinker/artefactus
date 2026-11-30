using Artefactus.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Artefactus.Core;

public sealed partial class ArtifactStore
{
    // ---------------------------------------------------------------- trash

    public Task SoftDeleteAsync(string id, CancellationToken ct = default) => Task.Run(async () =>
    {
        var key = RequireId(id);
        var events = new List<ArtifactChange>();
        using (await _locks.AcquireAsync(key, ct).ConfigureAwait(false))
        {
            var row = LoadRow(key);
            if (row.Deleted) return;
            await SoftDeleteLockedAsync(key, events, ct).ConfigureAwait(false);
        }

        Raise(events);
    }, ct);

    async Task SoftDeleteLockedAsync(string id, List<ArtifactChange> events, CancellationToken ct)
    {
        await _db.WriteAsync((connection, transaction) =>
            Sql.Command(connection, transaction, "UPDATE artifacts SET deleted_at = @now WHERE id = @id AND deleted_at IS NULL")
                .With("@now", Now()).With("@id", id).Execute(), ct).ConfigureAwait(false);
        events.Add(new ArtifactChange(ArtifactChangeKind.Deleted, id));
    }

    public Task RestoreAsync(string id, CancellationToken ct = default) => Task.Run(async () =>
    {
        var key = RequireId(id);
        var events = new List<ArtifactChange>();
        using (await _locks.AcquireAsync(key, ct).ConfigureAwait(false))
        {
            var row = LoadRow(key);
            if (!row.Deleted) return;
            await _db.WriteAsync((connection, transaction) =>
                Sql.Command(connection, transaction, "UPDATE artifacts SET deleted_at = NULL, touched_at = @now WHERE id = @id")
                    .With("@now", Now()).With("@id", key).Execute(), ct).ConfigureAwait(false);
            events.Add(new ArtifactChange(ArtifactChangeKind.Restored, key, row.CurrentVersion));
        }

        Raise(events);
    }, ct);

    public Task PurgeAsync(string id, CancellationToken ct = default) => Task.Run(async () =>
    {
        var key = RequireId(id);
        var events = new List<ArtifactChange>();
        using (await _locks.AcquireAsync(key, ct).ConfigureAwait(false))
        {
            var row = LoadRow(key);
            if (!row.Deleted)
                throw ArtefactusException.Invalid($"The artifact '{key}' is not in the trash.", "Move it to the trash first.");
            await PurgeLockedAsync(key, events, ct).ConfigureAwait(false);
        }

        Raise(events);
    }, ct);

    /// <summary>Removes the rows first, then the folder and the thumbnails; a crash in between leaves only an unreachable folder.</summary>
    async Task PurgeLockedAsync(string id, List<ArtifactChange> events, CancellationToken ct)
    {
        await _db.WriteAsync((connection, transaction) =>
        {
            Sql.Command(connection, transaction, "DELETE FROM artifact_tags WHERE artifact_id = @id").With("@id", id).Execute();
            Sql.Command(connection, transaction, "DELETE FROM versions WHERE artifact_id = @id").With("@id", id).Execute();
            Sql.Command(connection, transaction, "DELETE FROM artifacts WHERE id = @id").With("@id", id).Execute();
        }, ct).ConfigureAwait(false);

        Suppress(id);
        TryDelete(_paths.ArtifactFolder(id));
        DeleteThumbnails(id, null);
        events.Add(new ArtifactChange(ArtifactChangeKind.Purged, id));
    }

    /// <summary>Removes thumbnails of one version, or of every version when <paramref name="version"/> is null.</summary>
    void DeleteThumbnails(string id, int? version)
    {
        if (version is { } number)
        {
            TryDelete(_paths.Thumbnail(id, number));
            TryDelete(_paths.LegacyThumbnail(id, number));
            return;
        }

        if (!Directory.Exists(_paths.Thumbs)) return;
        foreach (var file in Directory.EnumerateFiles(_paths.Thumbs, id + "-v*.png")) TryDelete(file);
    }

    // ---------------------------------------------------------------- categories

    public Task<IReadOnlyList<CategoryInfo>> GetCategoriesAsync(CancellationToken ct = default) =>
        Task.Run(() => _db.Read(connection => Categories(connection, null)), ct);

    static IReadOnlyList<CategoryInfo> Categories(SqliteConnection connection, SqliteTransaction? transaction) =>
        Sql.Command(connection, transaction, """
                SELECT c.id, c.name, c.sort,
                       (SELECT count(*) FROM artifacts a WHERE a.category_id = c.id AND a.deleted_at IS NULL)
                FROM categories c WHERE c.deleted_at IS NULL ORDER BY c.sort, c.name COLLATE NOCASE
                """)
            .List(r => new CategoryInfo(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3)));

    public Task<CategoryInfo> CreateCategoryAsync(string name, CancellationToken ct = default) => Task.Run(async () =>
    {
        var clean = CategoryName(name);
        var (info, created) = await _db.WriteAsync((connection, transaction) =>
        {
            var made = false;
            var id = FindOrCreateCategory(connection, transaction, clean, Now(), ref made);
            return (Categories(connection, transaction).First(c => c.Id == id), made);
        }, ct).ConfigureAwait(false);
        if (created) Raise([new ArtifactChange(ArtifactChangeKind.CategoriesChanged, null)]);
        return info;
    }, ct);

    public Task RenameCategoryAsync(string id, string name, CancellationToken ct = default) => Task.Run(async () =>
    {
        var clean = CategoryName(name);
        await _db.WriteAsync((connection, transaction) =>
        {
            var key = RequireCategory(connection, transaction, id);
            var other = Sql.Command(connection, transaction,
                    "SELECT id FROM categories WHERE name = @name COLLATE NOCASE AND deleted_at IS NULL AND id <> @id")
                .With("@name", clean).With("@id", key).Text();
            if (other is not null)
                throw new ArtefactusException(ArtefactusException.Conflict, $"A category named '{clean}' already exists.",
                    "Merge the two categories instead.");
            Sql.Command(connection, transaction, "UPDATE categories SET name = @name WHERE id = @id")
                .With("@name", clean).With("@id", key).Execute();
        }, ct).ConfigureAwait(false);
        Raise([new ArtifactChange(ArtifactChangeKind.CategoriesChanged, null)]);
    }, ct);

    public Task DeleteCategoryAsync(string id, CancellationToken ct = default) => Task.Run(async () =>
    {
        await _db.WriteAsync((connection, transaction) =>
        {
            var key = RequireCategory(connection, transaction, id);
            Sql.Command(connection, transaction, "UPDATE artifacts SET category_id = NULL WHERE category_id = @id").With("@id", key).Execute();
            Sql.Command(connection, transaction, "UPDATE categories SET deleted_at = @now WHERE id = @id")
                .With("@now", Now()).With("@id", key).Execute();
        }, ct).ConfigureAwait(false);
        Raise([new ArtifactChange(ArtifactChangeKind.CategoriesChanged, null)]);
    }, ct);

    public Task MergeCategoriesAsync(string fromId, string intoId, CancellationToken ct = default) => Task.Run(async () =>
    {
        await _db.WriteAsync((connection, transaction) =>
        {
            var from = RequireCategory(connection, transaction, fromId);
            var into = RequireCategory(connection, transaction, intoId);
            if (from == into) throw ArtefactusException.Invalid("A category cannot be merged into itself.", "Choose two different categories.");
            Sql.Command(connection, transaction, "UPDATE artifacts SET category_id = @into WHERE category_id = @from")
                .With("@into", into).With("@from", from).Execute();
            Sql.Command(connection, transaction, "UPDATE categories SET deleted_at = @now WHERE id = @id")
                .With("@now", Now()).With("@id", from).Execute();
        }, ct).ConfigureAwait(false);
        Raise([new ArtifactChange(ArtifactChangeKind.CategoriesChanged, null)]);
    }, ct);

    static string CategoryName(string? name)
    {
        var clean = (name ?? string.Empty).Trim();
        if (clean.Length == 0) throw ArtefactusException.Invalid("The category name is empty.", "Give the category a name.");
        if (clean.Length > StoreLimits.MaxCategory)
            throw ArtefactusException.Invalid($"The category name is longer than {StoreLimits.MaxCategory} characters.", "Shorten it.");
        return clean;
    }

    static string RequireCategory(SqliteConnection connection, SqliteTransaction transaction, string? id)
    {
        var key = (id ?? string.Empty).Trim().ToUpperInvariant();
        var found = Sql.Command(connection, transaction, "SELECT id FROM categories WHERE id = @id AND deleted_at IS NULL").With("@id", key).Text();
        return found ?? throw new ArtefactusException(ArtefactusException.NotFound, $"There is no category '{id}'.", "Reload the categories.");
    }

    /// <summary>The id of the live category with this name (ignoring case); a new category when there is none.</summary>
    static string FindOrCreateCategory(SqliteConnection connection, SqliteTransaction transaction, string name, string now, ref bool created)
    {
        var existing = Sql.Command(connection, transaction, "SELECT id FROM categories WHERE name = @name COLLATE NOCASE AND deleted_at IS NULL")
            .With("@name", name).Text();
        if (existing is not null) return existing;
        var id = Ulid.New().ToString();
        var sort = Sql.Command(connection, transaction, "SELECT coalesce(max(sort), 0) + 1 FROM categories").Number();
        Sql.Command(connection, transaction, "INSERT INTO categories(id, name, sort, created_at) VALUES(@id, @name, @sort, @now)")
            .With("@id", id).With("@name", name).With("@sort", sort).With("@now", now).Execute();
        created = true;
        return id;
    }
}
