using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;

[assembly: AvaloniaTestApplication(typeof(Artefactus.Desktop.Tests.TestAppBuilder))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Artefactus.Desktop.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>
/// Saves a rendering of a window when <c>ARTEFACTUS_SHOTS</c> names a folder; on a normal run the windows are only exercised.
/// </summary>
public static class Shots
{
    public static string? Save(Avalonia.Controls.TopLevel window, string name)
    {
        // A change made just before the call is laid out and drawn first, or the frame shows the state before it.
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("The window rendered no frame.");
        var folder = Environment.GetEnvironmentVariable("ARTEFACTUS_SHOTS");
        if (string.IsNullOrWhiteSpace(folder)) return null;
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".png");
        using var stream = File.Create(path);
        frame.Save(stream);
        return path;
    }
}

/// <summary>A folder of its own under the temp folder for one test; removed again by the test that made it.</summary>
public sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "artefactus-desktop-tests", Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string relative, string content)
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, content);
        return full;
    }

    public void Dispose()
    {
        try
        {
            // Only the folder this instance created, under the temp folder.
            if (Path.StartsWith(System.IO.Path.GetTempPath(), StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A file still open by the system; the temp folder keeps it.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>A main view model over fakes, as the window tests and the model tests use it.</summary>
public sealed class Harness : IDisposable
{
    public Harness(FakeArtifactStore? store = null, int pageSize = FeedViewModel.DefaultPageSize, ArtefactusSettings? settings = null,
        FakeClock? clock = null)
    {
        Clock = clock ?? new FakeClock();
        Store = store ?? SampleData.Store(10, Clock);
        Settings = new FakeSettingsStore(settings ?? SampleData.Settings());
        Model = new MainViewModel(Store, Settings, Styles, Clock, Dispatcher, Browser, Clipboard, Shell, Confirmer, pageSize: pageSize);
        Model.Feed.SearchDelay = TimeSpan.Zero;
        Model.Viewer.ReloadDelay = TimeSpan.Zero;
    }

    public FakeClock Clock { get; }
    public FakeArtifactStore Store { get; }
    public FakeSettingsStore Settings { get; }
    public FakeStyleRegistry Styles { get; } = new();
    public ImmediateDispatcher Dispatcher { get; } = new();
    public FakeBrowser Browser { get; } = new();
    public FakeClipboard Clipboard { get; } = new();
    public FakeShell Shell { get; } = new();
    public FakeConfirmer Confirmer { get; } = new();
    public FakeViewer Viewer { get; } = new();
    public MainViewModel Model { get; }

    public FeedViewModel Feed => Model.Feed;

    public MainWindow Window() => new(Model, Viewer, Settings, () => { });

    public void Dispose() => Model.Dispose();
}
