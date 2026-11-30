using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Artefactus.Core.Storage;

namespace Artefactus.Core.Tests;

internal static class TestLogSetup
{
    /// <summary>Every test run logs into one folder under the temp directory, never into a test root that is removed.</summary>
    [ModuleInitializer]
    internal static void Initialize() =>
        Log.Initialize(Path.Combine(Path.GetTempPath(), "artefactus-tests", "logs"));
}

/// <summary>A data root of its own for one test; removed (only this folder) when the test ends.</summary>
internal sealed class TestRoot : IDisposable
{
    public TestRoot()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "artefactus-tests", Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(Path);
        Paths = new ArtefactusPaths(System.IO.Path.Combine(Path, "data"));
    }

    public string Path { get; }

    public ArtefactusPaths Paths { get; }

    /// <summary>A folder inside the test root but outside the data root (sources for imports, link targets).</summary>
    public string Outside(string name)
    {
        var folder = System.IO.Path.Combine(Path, "outside", name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    public void Dispose()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                RemoveLinks(Path);
                if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100 * (attempt + 1));
            }
        }
    }

    /// <summary>Links made by a test are removed as links first, so cleanup never walks into what they point to.</summary>
    static void RemoveLinks(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                if (entry is DirectoryInfo) Directory.Delete(entry.FullName, recursive: false);
                else entry.Delete();
            }
            else if (entry is DirectoryInfo)
            {
                RemoveLinks(entry.FullName);
            }
        }
    }
}

internal sealed class ManualClock(DateTimeOffset start) : IClock
{
    public ManualClock() : this(new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero))
    {
    }

    public DateTimeOffset UtcNow { get; set; } = start;

    public void Advance(TimeSpan by) => UtcNow += by;
}

internal sealed class MemorySettings(ArtefactusSettings? initial = null) : ISettingsStore
{
    public ArtefactusSettings Current { get; private set; } = initial ?? new ArtefactusSettings();

    public event EventHandler<ArtefactusSettings>? Changed;

    public void Update(Func<ArtefactusSettings, ArtefactusSettings> change)
    {
        Current = change(Current);
        Changed?.Invoke(this, Current);
    }
}

/// <summary>A store on a test root with a manual clock; the watcher and background retention are off unless asked for.</summary>
internal sealed class StoreHarness : IAsyncDisposable
{
    StoreHarness(TestRoot root, ManualClock clock, MemorySettings settings, ArtifactStore store)
    {
        Root = root;
        Clock = clock;
        Settings = settings;
        Store = store;
        Store.Changed += (_, change) =>
        {
            lock (Events) Events.Add(change);
        };
    }

    public TestRoot Root { get; }
    public ManualClock Clock { get; }
    public MemorySettings Settings { get; }
    public ArtifactStore Store { get; private set; }
    public List<ArtifactChange> Events { get; } = [];
    public ArtefactusPaths Paths => Root.Paths;

    public static async Task<StoreHarness> OpenAsync(ArtefactusSettings? settings = null, StoreOptions? options = null)
    {
        var root = new TestRoot();
        var clock = new ManualClock();
        var memory = new MemorySettings(settings);
        var store = await ArtifactStore.OpenAsync(root.Paths, memory, clock,
            options ?? new StoreOptions { WatchWorkingFolders = false, BackgroundRetention = false }, CancellationToken.None);
        return new StoreHarness(root, clock, memory, store);
    }

    /// <summary>Closes the store and opens it again on the same data, as a restart of the program does.</summary>
    public async Task ReopenAsync()
    {
        Store.Dispose();
        Store = await ArtifactStore.OpenAsync(Root.Paths, Settings, Clock,
            new StoreOptions { WatchWorkingFolders = false, BackgroundRetention = false }, CancellationToken.None);
        Store.Changed += (_, change) =>
        {
            lock (Events) Events.Add(change);
        };
    }

    public List<ArtifactChange> EventsOf(ArtifactChangeKind kind)
    {
        lock (Events) return Events.Where(e => e.Kind == kind).ToList();
    }

    public async Task<string> DraftAsync(string title = "Draft", string? project = null)
    {
        var created = await Store.CreateAsync(new CreateArtifactRequest(title, Project: project));
        return created.Id;
    }

    public async Task<CreateResult> PublishedAsync(string html, string title = "Page", string? project = null, string? category = null,
        IReadOnlyList<string>? tags = null)
    {
        return await Store.CreateAsync(new CreateArtifactRequest(title, Project: project, Category: category, Tags: tags,
            Files: [new ArtifactFile("index.html", html, null)]));
    }

    public string Working(string id) => Paths.WorkingFolder(id);

    public void Write(string id, string relative, string text)
    {
        var path = System.IO.Path.Combine(Working(id), relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    public async Task<string?> ReadAsync(string id, int? version = null, string path = "")
    {
        var file = await Store.OpenContentAsync(id, version, path);
        if (file is null) return null;
        using (file.Content)
        {
            using var reader = new StreamReader(file.Content, Encoding.UTF8);
            return await reader.ReadToEndAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        Store.Dispose();
        await Task.Yield();
        Root.Dispose();
    }
}

internal static class Html
{
    public static string Page(string title, string body = "<p>Hello</p>") =>
        $"<!doctype html><html><head><meta charset=\"utf-8\"><title>{title}</title></head><body>{body}</body></html>";
}

internal static class Links
{
    /// <summary>Makes a directory junction (no privilege needed) or a symbolic link; returns false when neither works.</summary>
    public static bool TryCreateDirectoryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Without developer mode a symbolic link needs a privilege; a junction does not.
        }

        var start = new ProcessStartInfo("cmd.exe")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        start.ArgumentList.Add("/c");
        start.ArgumentList.Add("mklink");
        start.ArgumentList.Add("/J");
        start.ArgumentList.Add(link);
        start.ArgumentList.Add(target);
        using var process = Process.Start(start)!;
        process.WaitForExit(15000);
        return Directory.Exists(link) && (File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0;
    }
}
