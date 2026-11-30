using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>
/// One running copy per data folder: a named mutex in the local session (Windows) or an exclusive lock file elsewhere. The
/// lock goes away with the process, however it ends.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    Mutex? _mutex;
    FileStream? _lock;

    /// <summary>Twelve hex characters of a hash of the normalized folder path.</summary>
    public static string Hash(string dataFolder)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataFolder)).ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..12].ToLowerInvariant();
    }

    public static string MutexName(string dataFolder) => "Local\\Artefactus-" + Hash(dataFolder);

    public static SingleInstanceGuard? TryAcquire(string dataFolder)
    {
        if (OperatingSystem.IsWindows())
        {
            var mutex = new Mutex(true, MutexName(dataFolder), out var created);
            if (created) return new SingleInstanceGuard { _mutex = mutex };
            mutex.Dispose();
            return null;
        }

        Directory.CreateDirectory(dataFolder);
        try
        {
            return new SingleInstanceGuard
            {
                _lock = new FileStream(Path.Combine(dataFolder, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None),
            };
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_mutex is not null)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Released by the system when the owning thread ended.
            }

            _mutex.Dispose();
            _mutex = null;
        }

        _lock?.Dispose();
        _lock = null;
    }
}

/// <summary>A request from a second start to the running copy: "show", "import" or "update".</summary>
public sealed record InstanceRequest(
    string Command,
    string? Path = null,
    string? Title = null,
    string? Project = null,
    string? Category = null,
    IReadOnlyList<string>? Tags = null)
{
    public const string Show = "show";
    public const string Import = "import";
    public const string Update = "update";

    public static InstanceRequest ForImport(ImportCommand command) =>
        new(Import, System.IO.Path.GetFullPath(command.Path), command.Title, command.Project, command.Category, command.Tags);

    public ImportCommand ToImportCommand() => new(Path ?? "", Title, Project, Category, Tags ?? []);
}

public sealed record InstanceResponse(bool Ok, string? Message = null, string? Id = null, int Version = 0)
{
    /// <summary>What the running copy does once the answer has reached the other side (ending itself for an update).</summary>
    [JsonIgnore]
    public Action? AfterSent { get; init; }
}

[JsonSerializable(typeof(InstanceRequest))]
[JsonSerializable(typeof(InstanceResponse))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class InstanceJson : JsonSerializerContext;

/// <summary>
/// The pipe through which a second start talks to the running copy: one JSON line in, one JSON line out. The pipe is open
/// to the current user only. <c>Artefactus --import</c> and a plain second start both go this way, so they work whatever the
/// MCP port and the network settings are.
/// </summary>
public sealed class InstanceChannelServer : IAsyncDisposable
{
    const int MaxRequestBytes = 64 * 1024;

    readonly string _pipeName;
    readonly Func<InstanceRequest, Task<InstanceResponse>> _handle;
    readonly CancellationTokenSource _stop = new();
    Task? _loop;

    public InstanceChannelServer(string pipeName, Func<InstanceRequest, Task<InstanceResponse>> handle)
    {
        _pipeName = pipeName;
        _handle = handle;
    }

    public static string PipeNameFor(string dataRoot) => "Artefactus-" + SingleInstanceGuard.Hash(dataRoot);

    public void Start() => _loop ??= Task.Run(() => LoopAsync(_stop.Token));

    async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                await ServeAsync(pipe, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                AppLog.Warn("A request from a second start failed: " + e.Message);
                // A pipe name taken by someone else must not spin the loop.
                if (e is UnauthorizedAccessException) await Task.Delay(1000, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // Whatever went wrong with one request, the next second start must still be answered.
                AppLog.Error("A request from a second start failed; the next one is still answered.", e);
                await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        var line = await ReadLineAsync(pipe, ct).ConfigureAwait(false);
        InstanceResponse response;
        var request = line is null ? null : JsonSerializer.Deserialize(line, InstanceJson.Default.InstanceRequest);
        if (request is null)
        {
            response = new InstanceResponse(false, "The request could not be read.");
        }
        else
        {
            try
            {
                response = await _handle(request).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                response = new InstanceResponse(false, e.Message);
            }
        }

        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response, InstanceJson.Default.InstanceResponse) + "\n");
        await pipe.WriteAsync(bytes, ct).ConfigureAwait(false);
        await pipe.FlushAsync(ct).ConfigureAwait(false);
        // The answer must reach the other side before this end of the pipe goes away.
        if (OperatingSystem.IsWindows()) pipe.WaitForPipeDrain();
        response.AfterSent?.Invoke();
    }

    internal static async Task<string?> ReadLineAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new List<byte>();
        var one = new byte[1];
        while (buffer.Count < MaxRequestBytes)
        {
            var read = await stream.ReadAsync(one, ct).ConfigureAwait(false);
            if (read == 0) break;
            if (one[0] == (byte)'\n') return Encoding.UTF8.GetString(buffer.ToArray());
            buffer.Add(one[0]);
        }

        return buffer.Count == 0 ? null : Encoding.UTF8.GetString(buffer.ToArray());
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null) await _loop.ConfigureAwait(false);
        _stop.Dispose();
    }
}

public static class InstanceChannelClient
{
    /// <summary>Sends one request to the running copy; null when nothing answers within <paramref name="timeout"/>.</summary>
    public static async Task<InstanceResponse?> SendAsync(string pipeName, InstanceRequest request, TimeSpan timeout)
    {
        using var limit = new CancellationTokenSource(timeout);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(limit.Token).ConfigureAwait(false);
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, InstanceJson.Default.InstanceRequest) + "\n");
            await pipe.WriteAsync(bytes, limit.Token).ConfigureAwait(false);
            await pipe.FlushAsync(limit.Token).ConfigureAwait(false);
            var line = await InstanceChannelServer.ReadLineAsync(pipe, limit.Token).ConfigureAwait(false);
            return line is null ? null : JsonSerializer.Deserialize(line, InstanceJson.Default.InstanceResponse);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or TimeoutException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>The import of the command line, the same for the running copy and for a start with no copy running.</summary>
public static class CommandLineImport
{
    public static async Task<InstanceResponse> RunAsync(IArtifactStore store, ImportCommand command, CancellationToken ct = default)
    {
        string path;
        try
        {
            path = Path.GetFullPath(command.Path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new InstanceResponse(false, "Not a valid path: " + command.Path);
        }

        if (!ImportPlanner.IsAcceptable(path))
            return new InstanceResponse(false, "Only an existing .html/.htm file or a folder can be imported: " + path);

        var request = new CreateArtifactRequest(
            string.IsNullOrWhiteSpace(command.Title) ? ImportPlanner.GuessTitle(path) : command.Title.Trim(),
            Project: string.IsNullOrWhiteSpace(command.Project) ? null : command.Project.Trim(),
            Category: string.IsNullOrWhiteSpace(command.Category) ? null : command.Category.Trim(),
            Tags: command.Tags.Count == 0 ? null : command.Tags,
            Source: ArtifactSource.Import);
        var result = await store.ImportAsync(path, request, ct).ConfigureAwait(false);
        var message = "Imported " + result.Id + " v" + result.Version + ": " + request.Title;
        if (result.Warnings.Count > 0) message += Environment.NewLine + string.Join(Environment.NewLine, result.Warnings.Select(w => "warning: " + w));
        return new InstanceResponse(true, message, result.Id, result.Version);
    }
}
