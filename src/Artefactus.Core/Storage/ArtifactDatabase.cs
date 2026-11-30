using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Artefactus.Core.Storage;

/// <summary>Small helpers around <see cref="SqliteCommand"/> so that every query names its parameters.</summary>
internal static class Sql
{
    public static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string text)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = text;
        return command;
    }

    public static SqliteCommand With(this SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    public static int Execute(this SqliteCommand command)
    {
        using (command) return command.ExecuteNonQuery();
    }

    public static long Number(this SqliteCommand command)
    {
        using (command) return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public static string? Text(this SqliteCommand command)
    {
        using (command) return command.ExecuteScalar() as string;
    }

    public static List<T> List<T>(this SqliteCommand command, Func<SqliteDataReader, T> read)
    {
        using (command)
        {
            using var reader = command.ExecuteReader();
            var result = new List<T>();
            while (reader.Read()) result.Add(read(reader));
            return result;
        }
    }

    public static T? Single<T>(this SqliteCommand command, Func<SqliteDataReader, T> read) where T : class
    {
        using (command)
        {
            using var reader = command.ExecuteReader();
            return reader.Read() ? read(reader) : null;
        }
    }

    public static string? StringOrNull(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}

/// <summary>One schema step: the SQL that turns version N-1 into version N.</summary>
internal sealed record Migration(int Version, string Sql);

/// <summary>
/// The SQLite file of the store (WAL). Every connection gets foreign keys and a busy timeout. Writes run one at a time under
/// a gate, each in one transaction; reads open their own short connections.
/// </summary>
internal sealed class ArtifactDatabase
{
    public const int SchemaVersion = 2;

    const string V1 = """
        CREATE TABLE categories(
          id TEXT PRIMARY KEY,
          name TEXT NOT NULL COLLATE NOCASE,
          sort INTEGER NOT NULL DEFAULT 0,
          created_at TEXT NOT NULL,
          deleted_at TEXT
        );
        CREATE UNIQUE INDEX ux_categories_name ON categories(name COLLATE NOCASE) WHERE deleted_at IS NULL;

        CREATE TABLE artifacts(
          id TEXT PRIMARY KEY,
          title TEXT NOT NULL,
          description TEXT,
          project TEXT,
          category_id TEXT REFERENCES categories(id),
          author TEXT,
          source TEXT NOT NULL CHECK(source IN ('mcp','import','drop')),
          state TEXT NOT NULL CHECK(state IN ('draft','published')),
          entry TEXT NOT NULL DEFAULT 'index.html',
          current_version INTEGER NOT NULL DEFAULT 0,
          created_at TEXT NOT NULL,
          updated_at TEXT NOT NULL,
          published_at TEXT,
          opened_at TEXT,
          seen INTEGER NOT NULL DEFAULT 0,
          hot INTEGER NOT NULL DEFAULT 1,
          size_bytes INTEGER NOT NULL DEFAULT 0,
          deleted_at TEXT,
          sort_at TEXT NOT NULL,
          touched_at TEXT,
          create_hash TEXT
        );
        CREATE INDEX ix_artifacts_feed ON artifacts(deleted_at, sort_at DESC, id DESC);
        CREATE INDEX ix_artifacts_trash ON artifacts(deleted_at DESC, id DESC);
        CREATE INDEX ix_artifacts_project ON artifacts(project COLLATE NOCASE);
        CREATE INDEX ix_artifacts_category ON artifacts(category_id);

        CREATE TABLE artifact_tags(
          artifact_id TEXT NOT NULL REFERENCES artifacts(id) ON DELETE CASCADE,
          tag TEXT NOT NULL,
          PRIMARY KEY(artifact_id, tag)
        );
        CREATE INDEX ix_artifact_tags_tag ON artifact_tags(tag);

        CREATE TABLE versions(
          artifact_id TEXT NOT NULL REFERENCES artifacts(id) ON DELETE CASCADE,
          version INTEGER NOT NULL,
          created_at TEXT NOT NULL,
          note TEXT,
          author TEXT,
          size_bytes INTEGER NOT NULL,
          sha256 TEXT,
          entry TEXT NOT NULL DEFAULT 'index.html',
          file_count INTEGER NOT NULL DEFAULT 0,
          PRIMARY KEY(artifact_id, version)
        );

        CREATE TABLE meta(
          key TEXT PRIMARY KEY,
          value TEXT
        );
        """;

    /// <summary>
    /// 0.1.39: the big word of a card as the author gave it; a version the owner removed keeps its row (so its number is
    /// never used again) with the time of the removal.
    /// </summary>
    const string V2 = """
        ALTER TABLE artifacts ADD COLUMN headline TEXT;
        ALTER TABLE versions ADD COLUMN deleted_at TEXT;
        """;

    /// <summary>The steps of the schema; step N turns version N-1 into N. A new step goes at the end, never edits an old one.</summary>
    internal static readonly IReadOnlyList<Migration> Migrations = [new Migration(1, V1), new Migration(2, V2)];

    readonly string _connectionString;
    readonly SemaphoreSlim _writeGate = new(1, 1);

    ArtifactDatabase(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            ForeignKeys = true,
            DefaultTimeout = 10,
        }.ToString();
    }

    public string Path { get; }

    /// <summary>Opens (creating when missing) and migrates the database file.</summary>
    public static ArtifactDatabase Open(string path, IReadOnlyList<Migration>? migrations = null)
    {
        var database = new ArtifactDatabase(path);
        using var connection = database.Connect();
        using (var wal = connection.CreateCommand())
        {
            wal.CommandText = "PRAGMA journal_mode=WAL;";
            wal.ExecuteScalar();
        }

        Migrate(connection, migrations ?? Migrations, database.Path);
        EnsureNodeId(connection);
        return database;
    }

    public SqliteConnection Connect()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA busy_timeout=10000; PRAGMA foreign_keys=ON;";
        command.ExecuteNonQuery();
        connection.CreateFunction("ulower", (string? value) => value?.ToLowerInvariant(), isDeterministic: true);
        return connection;
    }

    public T Read<T>(Func<SqliteConnection, T> work)
    {
        using var connection = Connect();
        return work(connection);
    }

    /// <summary>Runs one logical write in one transaction under the single writer gate.</summary>
    public async Task<T> WriteAsync<T>(Func<SqliteConnection, SqliteTransaction, T> work, CancellationToken ct = default)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var connection = Connect();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
            var result = work(connection, transaction);
            transaction.Commit();
            return result;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public Task WriteAsync(Action<SqliteConnection, SqliteTransaction> work, CancellationToken ct = default) =>
        WriteAsync((connection, transaction) =>
        {
            work(connection, transaction);
            return true;
        }, ct);

    public static long ReadUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    internal static void Migrate(SqliteConnection connection, IReadOnlyList<Migration> migrations, string databasePath)
    {
        var target = migrations.Count == 0 ? 0 : migrations[^1].Version;
        var version = ReadUserVersion(connection);
        if (version > target)
            throw new InvalidOperationException(
                $"The database uses schema version {version}; this build knows version {target}. Install a newer Artefactus.");
        if (version == target) return;

        if (version > 0) KeepCopyBeforeUpgrade(connection, version, databasePath);
        foreach (var step in migrations)
        {
            if (step.Version <= version) continue;
            using var transaction = connection.BeginTransaction();
            Sql.Command(connection, transaction, step.Sql).Execute();
            Sql.Command(connection, transaction, $"PRAGMA user_version = {step.Version.ToString(CultureInfo.InvariantCulture)};").Execute();
            transaction.Commit();
            Log.Info($"The database schema is now version {step.Version}.");
        }
    }

    /// <summary>The file is about to change shape: a copy next to it (backups\) is the way back. Nothing removes it.</summary>
    static void KeepCopyBeforeUpgrade(SqliteConnection connection, long version, string databasePath)
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(databasePath)!, "backups");
        Directory.CreateDirectory(folder);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var copy = System.IO.Path.Combine(folder, $"artefactus-before-upgrade-from-v{version}-{stamp}.db");
        for (var n = 2; File.Exists(copy); n++)
            copy = System.IO.Path.Combine(folder, $"artefactus-before-upgrade-from-v{version}-{stamp}-{n}.db");
        Sql.Command(connection, null, "VACUUM INTO @path").With("@path", copy).Execute();
        Log.Info($"The database is upgraded from schema version {version}; its copy before the upgrade is {copy}.");
    }

    /// <summary>A stable id of this machine's store for the future synchronisation.</summary>
    static void EnsureNodeId(SqliteConnection connection)
    {
        if (ReadUserVersion(connection) < 1) return;
        Sql.Command(connection, null, "INSERT OR IGNORE INTO meta(key, value) VALUES('node_id', @id)")
            .With("@id", Ulid.New().ToString()).Execute();
    }
}
