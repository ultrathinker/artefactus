using Artefactus.Core;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Artefactus.Desktop.Tests.Fakes;

public sealed class FakeClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
}

/// <summary>Runs posted work at once, on the calling thread.</summary>
public sealed class ImmediateDispatcher : IUiDispatcher
{
    public bool IsOnUiThread => true;

    public void Post(Action action) => action();
}

public sealed class FakeSettingsStore : ISettingsStore
{
    public FakeSettingsStore(ArtefactusSettings? initial = null) => Current = initial ?? new ArtefactusSettings();

    public ArtefactusSettings Current { get; private set; }

    public int Saves { get; private set; }

    public event EventHandler<ArtefactusSettings>? Changed;

    public void Update(Func<ArtefactusSettings, ArtefactusSettings> change)
    {
        Current = change(Current);
        Saves++;
        Changed?.Invoke(this, Current);
    }
}

public sealed class FakeStyleRegistry : IStyleRegistry
{
    readonly Dictionary<(string, string), string> _templates = new();

    public FakeStyleRegistry(string main = "artefactus")
    {
        MainStyleId = main;
        Packs =
        [
            new StylePack("anthropic-html", "Anthropic HTML", "Exemplary single-file pages: explainers, reviews, status reports.",
                "https://github.com/anthropics/html-effectiveness", "MIT", "Anthropic", [
                    new StyleTemplate("status-report", "Status report", "status-report.html"),
                    new StyleTemplate("code-review", "Code review", "code-review.html"),
                ], false),
            new StylePack("artefactus", "Artefactus", "The house style: calm tokens, light and dark themes, sortable tables, Chart.js.",
                null, null, null, [
                    new StyleTemplate("report", "Report", "report.html"),
                    new StyleTemplate("dashboard", "Dashboard", "dashboard.html"),
                    new StyleTemplate("data-table", "Data table", "data-table.html"),
                ], true),
        ];
        foreach (var pack in Packs)
            foreach (var template in pack.Templates)
                _templates[(pack.Id, template.Name)] =
                    $"<!doctype html><html><head><title>{template.Title}</title><link rel=\"stylesheet\" href=\"/_kit/{pack.Id}/style.css\"></head><body><h1>{template.Title}</h1></body></html>";
    }

    public IReadOnlyList<StylePack> Packs { get; set; }

    public string MainStyleId { get; private set; }

    public List<string> MainStyleChanges { get; } = [];

    public StylePack? Get(string id) => Packs.FirstOrDefault(p => p.Id == id);

    public void SetMainStyle(string id)
    {
        MainStyleChanges.Add(id);
        MainStyleId = id;
    }

    public string? ReadGuide(string id) => "# Guide";

    public string? ReadTemplate(string id, string name) => _templates.GetValueOrDefault((id, name));

    public string? TemplatePath(string id, string name) => null;

    public string? KitFilePath(string id, string relativePath) => null;
}

public sealed class FakeTokenStore : ILanTokenStore
{
    int _generation;

    public string Token { get; private set; } = "tok-0-abcdefghijklmnopqrstuvwxyz012345";

    public string GetOrCreate() => Token;

    public string Regenerate()
    {
        _generation++;
        Token = "tok-" + _generation + "-zyxwvutsrqponmlkjihgfedcba543210";
        return Token;
    }
}

public sealed class FakeServerControl : IServerControl
{
    public string McpLocalUrl { get; set; } = "http://127.0.0.1:39300/mcp";

    public IReadOnlyList<string> McpLanUrls { get; set; } = ["http://192.168.1.20:39300/mcp"];

    public bool IsRunning { get; set; } = true;

    public string? LastError { get; set; }

    public int Restarts { get; private set; }

    public event EventHandler? StatusChanged;

    public Task RestartAsync()
    {
        Restarts++;
        StatusChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public IReadOnlyList<Artefactus.Server.LanProbeResult> LanResults { get; set; } =
        [new("http://192.168.1.20:39300/mcp", true, "The server answered on this address with the token.")];

    public int LanTests { get; private set; }

    public Task<IReadOnlyList<Artefactus.Server.LanProbeResult>> TestLanAsync()
    {
        LanTests++;
        return Task.FromResult(LanResults);
    }
}

public sealed class FakeAutostart : IAutostart
{
    public bool IsEnabled { get; set; }

    public bool CanRegister { get; set; } = true;

    public List<bool> Calls { get; } = [];

    public void Set(bool enabled)
    {
        Calls.Add(enabled);
        if (enabled && !CanRegister) throw new InvalidOperationException("not installed");
        IsEnabled = enabled;
    }
}

public sealed class FakeRunKey : IRunKey
{
    public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? Read(string name) => Values.GetValueOrDefault(name);

    public void Write(string name, string? value)
    {
        if (value is null) Values.Remove(name);
        else Values[name] = value;
    }
}

public sealed class FakeBrowser : IBrowserLauncher
{
    public List<string> Opened { get; } = [];

    public void Open(string url) => Opened.Add(url);
}

public sealed class FakeClipboard : IClipboardService
{
    public string? Text { get; private set; }

    public Task SetTextAsync(string text)
    {
        Text = text;
        return Task.CompletedTask;
    }
}

public sealed class FakeShell : IShellService
{
    public List<string> Folders { get; } = [];

    public void OpenFolder(string path) => Folders.Add(path);
}

public sealed class FakeConfirmer : IConfirmer
{
    public bool Answer { get; set; } = true;

    public List<string> Questions { get; } = [];

    public Task<bool> ConfirmAsync(string title, string message, string confirmLabel)
    {
        Questions.Add(message);
        return Task.FromResult(Answer);
    }

    /// <summary>What the owner does with the tick box of a question that has one.</summary>
    public bool OptionAnswer { get; set; }

    /// <summary>The labels of the tick boxes that were offered.</summary>
    public List<string> Options { get; } = [];

    public Task<ConfirmAnswer> ConfirmAsync(string title, string message, string confirmLabel, string option)
    {
        Questions.Add(message);
        Options.Add(option);
        return Task.FromResult(new ConfirmAnswer(Answer, Answer && OptionAnswer));
    }
}

public sealed class FakeTrayHost : ITrayHost
{
    public TrayState? State { get; private set; }

    public bool Disposed { get; private set; }

    public event EventHandler? OpenRequested;
    public event EventHandler? ToggleRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? PauseToggled;
    public event EventHandler? QuitRequested;

    public void Update(TrayState state) => State = state;

    public void ClickOpen() => OpenRequested?.Invoke(this, EventArgs.Empty);
    public void ClickIcon() => ToggleRequested?.Invoke(this, EventArgs.Empty);
    public void ClickSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);
    public void ClickPause() => PauseToggled?.Invoke(this, EventArgs.Empty);
    public void ClickQuit() => QuitRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose() => Disposed = true;
}

public sealed class FakeToastHost : IToastHost
{
    public List<(ToastContent Content, Action Activate)> Shown { get; } = [];

    public void Show(ToastContent content, Action activate) => Shown.Add((content, activate));

    public void Dispose()
    {
    }
}

/// <summary>
/// The stand-in for the web view: a plain panel that prints the address it was asked to show, so headless snapshots show
/// where the page would be. It records every call.
/// </summary>
public sealed class FakeViewer : IArtifactViewer
{
    readonly TextBlock _label = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
        FontSize = 13,
        Foreground = new SolidColorBrush(Color.FromRgb(0x2F, 0x3A, 0x4F)),
    };

    public FakeViewer()
    {
        View = new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
                EndPoint = new Avalonia.RelativePoint(1, 1, Avalonia.RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.FromRgb(0xEE, 0xF2, 0xFA), 0), new GradientStop(Color.FromRgb(0xDD, 0xE6, 0xF7), 1) },
            },
            Child = _label,
        };
    }

    public Control View { get; }

    public bool IsAvailable => true;

    public List<Uri> Navigations { get; } = [];
    public List<(string Html, Uri BaseUri)> Documents { get; } = [];
    public NavigationPolicy? Policy { get; private set; }
    public int Reloads { get; private set; }
    public int Clears { get; private set; }

    public event EventHandler<Uri>? NavigationBlocked;
    public event EventHandler<ViewerCommand>? CommandRequested;

    public void Navigate(Uri url, NavigationPolicy policy)
    {
        Navigations.Add(url);
        Policy = policy;
        _label.Text = "Web view\n" + url.AbsoluteUri;
    }

    public void ShowHtml(string html, Uri baseUri, NavigationPolicy policy)
    {
        Documents.Add((html, baseUri));
        Policy = policy;
        _label.Text = "Web view (template)\nbase " + baseUri.AbsoluteUri;
    }

    public List<(string Id, string? Selector, string? Text, int? Y)> Places { get; } = [];

    public Task<bool?> ShowPlaceAsync(string artifactId, string? selector, string? text, int? y)
    {
        Places.Add((artifactId, selector, text, y));
        return Task.FromResult<bool?>(selector != "#missing");
    }

    public bool FullPage { get; private set; }
    public int PageFocuses { get; private set; }

    public void SetFullPage(bool full) => FullPage = full;

    public void FocusPage() => PageFocuses++;

    public int KeyboardTakes { get; private set; }

    public void KeyboardTaken() => KeyboardTakes++;

    public void Reload() => Reloads++;

    public void Clear()
    {
        Clears++;
        _label.Text = "";
    }

    public void Block(Uri address) => NavigationBlocked?.Invoke(this, address);

    public void Press(ViewerCommand command) => CommandRequested?.Invoke(this, command);
}

public sealed class FakeCapturer : IThumbnailCapturer
{
    readonly Func<Uri, int, byte[]?> _picture;
    int _running;

    public FakeCapturer(Func<Uri, int, byte[]?> picture) => _picture = picture;

    public bool IsAvailable { get; set; } = true;

    public List<(Uri Url, int Budget)> Calls { get; } = [];

    public int MaxConcurrent { get; private set; }

    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(5);

    public async Task<bool> CaptureAsync(Uri url, string outputPng, int virtualTimeBudgetMs, CancellationToken ct)
    {
        var now = Interlocked.Increment(ref _running);
        MaxConcurrent = Math.Max(MaxConcurrent, now);
        try
        {
            lock (Calls) Calls.Add((url, virtualTimeBudgetMs));
            await Task.Delay(Delay, ct);
            var bytes = _picture(url, virtualTimeBudgetMs);
            if (bytes is null) return false;
            await File.WriteAllBytesAsync(outputPng, bytes, ct);
            return true;
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }
}

/// <summary>Reads the first byte of the fake "PNG": 0 means blank.</summary>
public sealed class FakeImaging : IThumbnailImaging
{
    public bool IsMostlyBlank(string png) => File.ReadAllBytes(png) is [0, ..];

    public void Scale(string sourcePng, string targetPng, int width, int height) => File.Copy(sourcePng, targetPng, overwrite: true);
}
