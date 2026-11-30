using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;

namespace Artefactus.Desktop;

/// <summary>
/// The real viewer: one <see cref="NativeWebView"/> (WebView2 on Windows) for the life of the window, with its profile in
/// the data root, the navigation policy of the shown page and the lock-down of <see cref="WebView2Hardening"/>. The native
/// view is an HWND: nothing of the window may be drawn over it, so the window hides this control instead of covering it.
/// </summary>
public sealed class WebArtifactViewer : IArtifactViewer, IDisposable
{
    readonly string _userDataFolder;
    /// <summary>The rounding of the corners of a shown page, the same as the frame around it (Border.panel.page).</summary>
    internal const double PageCornerRadius = 22;

    readonly Panel _host = new();

    // What the window draws under the page (the background of the web control) is cut round like the page, so the
    // rounded corners show the wall, not a square of that background.
    readonly Border _frame;
    readonly HashSet<string> _externalHosts = new(StringComparer.OrdinalIgnoreCase);
    NativeWebView? _web;
    WebView2Hardening? _hardening;
    RoundedNativeCorners? _corners;
    PageKeyboard? _keyboard;
    Uri? _lastUrl;
    readonly Queue<DateTime> _browserRestarts = new();
    (string Host, double Offset)? _scrollWhenLoaded;
    (string Host, string Script, TaskCompletionSource<bool?> Done)? _placeWhenLoaded;
    Uri? _loadedSource;
    NavigationPolicy _policy = NavigationPolicy.Nothing;
    Action? _pending;
    bool _adapterReady;
    bool _disposed;

    public WebArtifactViewer(string userDataFolder)
    {
        _userDataFolder = userDataFolder;
        _frame = new Border { CornerRadius = new Avalonia.CornerRadius(PageCornerRadius), ClipToBounds = true, Child = _host };
        IsAvailable = DetectEngine();
        if (!IsAvailable)
        {
            _host.Children.Add(new TextBlock
            {
                Text = Strings.WebViewMissing,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Opacity = 0.7,
            });
        }
    }

    public Control View => _frame;

    public bool IsAvailable { get; }

    public event EventHandler<Uri>? NavigationBlocked;

    public event EventHandler<ViewerCommand>? CommandRequested;

    public void Navigate(Uri url, NavigationPolicy policy)
    {
        if (!IsAvailable || _disposed) return;
        _policy = policy;
        _externalHosts.Clear();
        _loadedSource = null;
        _lastUrl = url;
        var web = EnsureWebView();
        if (web.Source == url) web.Refresh();
        else web.Source = url;
    }

    public void ShowHtml(string html, Uri baseUri, NavigationPolicy policy)
    {
        if (!IsAvailable || _disposed) return;
        _policy = policy;
        _externalHosts.Clear();
        var web = EnsureWebView();
        RunWhenReady(() => web.NavigateToString(html, baseUri));
    }

    public void SetFullPage(bool full)
    {
        _frame.CornerRadius = new Avalonia.CornerRadius(full ? 0 : PageCornerRadius);
        if (_corners is not null) _corners.Square = full;
    }

    public void KeyboardTaken() => _keyboard?.Forget();

    public void FocusPage()
    {
        if (!_adapterReady || _hardening?.GiveKeyboard() is not { } result) return;
        if (result != 0) AppLog.Debug("The browser did not take the keyboard (0x" + result.ToString("X8") + ").");
    }

    public void Reload()
    {
        if (_web is not null && _adapterReady) _web.Refresh();
    }

    public void Clear()
    {
        if (_web is null) return;
        _policy = NavigationPolicy.Nothing;
        _web.Source = new Uri("about:blank");
    }

    NativeWebView EnsureWebView()
    {
        if (_web is not null) return _web;
        // Nothing of the window is drawn under the page: in the cut-round corners the wall and the shadows show, never a
        // background of the web view itself.
        // Not focusable for Avalonia: the control would hand the keyboard to the browser by itself whenever Avalonia
        // focuses it (on activation, when the browser is created), with a call that throws while the window is minimized
        // - that ended the program. The page still takes the keyboard when it is clicked (the browser does that itself),
        // and PageKeyboard gives it back after the owner returns to the window, with a call that cannot throw.
        var web = new NativeWebView { Background = Avalonia.Media.Brushes.Transparent, Focusable = false };
        web.EnvironmentRequested += OnEnvironmentRequested;
        web.AdapterCreated += OnAdapterCreated;
        web.AdapterDestroyed += OnAdapterDestroyed;
        web.NavigationStarted += OnNavigationStarted;
        web.NewWindowRequested += OnNewWindowRequested;
        web.WebResourceRequested += OnWebResourceRequested;
        web.NavigationCompleted += OnNavigationCompleted;
        _host.Children.Add(web);
        _corners = RoundedNativeCorners.Attach(web, PageCornerRadius);
        _keyboard = PageKeyboard.Attach(web, () => _adapterReady ? _hardening?.GiveKeyboard() : null);
        _web = web;
        return web;
    }

    /// <summary>
    /// The browser behind the web view ended (it crashed or was closed from outside): the dead web view is taken out and
    /// a new one shows the same page. Not more than three times a minute, so a browser that cannot run does not spin.
    /// </summary>
    void RestartBrowser()
    {
        if (_disposed || _web is null) return;
        var now = DateTime.UtcNow;
        while (_browserRestarts.Count > 0 && now - _browserRestarts.Peek() > TimeSpan.FromMinutes(1)) _browserRestarts.Dequeue();
        if (_browserRestarts.Count >= 3)
        {
            AppLog.Error("The browser of the page ended again and again; it is not started any more until the next artifact is shown.");
            return;
        }

        _browserRestarts.Enqueue(now);
        AppLog.Warn("The browser of the page ended; a new one is started.");
        var url = _lastUrl;
        var policy = _policy;
        var full = _corners?.Square == true;
        DropWebView();
        if (url is null) return;
        Navigate(url, policy);
        if (full) SetFullPage(true);
    }

    void DropWebView()
    {
        if (_web is not { } web) return;
        _web = null;
        _adapterReady = false;
        _loadedSource = null;
        _pending = null;
        _hardening?.Dispose();
        _hardening = null;
        _corners?.Dispose();
        _corners = null;
        _keyboard?.Dispose();
        _keyboard = null;
        web.EnvironmentRequested -= OnEnvironmentRequested;
        web.AdapterCreated -= OnAdapterCreated;
        web.AdapterDestroyed -= OnAdapterDestroyed;
        web.NavigationStarted -= OnNavigationStarted;
        web.NewWindowRequested -= OnNewWindowRequested;
        web.WebResourceRequested -= OnWebResourceRequested;
        web.NavigationCompleted -= OnNavigationCompleted;
        try
        {
            _host.Children.Remove(web);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Warn("The dead web view could not be taken out cleanly: " + e.Message);
        }
    }

    void RunWhenReady(Action action)
    {
        if (_adapterReady) action();
        else _pending = action;
    }

    void OnEnvironmentRequested(object? sender, WebViewEnvironmentRequestedEventArgs e)
    {
        e.EnableDevTools = false;
        if (e is WindowsWebView2EnvironmentRequestedEventArgs webView2)
        {
            // The profile (cache, cookies, local storage of the pages) lives in the data root, never next to the program.
            Directory.CreateDirectory(_userDataFolder);
            webView2.UserDataFolder = _userDataFolder;
            webView2.AllowSingleSignOnUsingOSPrimaryAccount = false;
        }
    }

    void OnAdapterCreated(object? sender, WebViewAdapterEventArgs e)
    {
        _adapterReady = true;
        _hardening?.Dispose();
        _hardening = WebView2Hardening.TryAttach(e.TryGetPlatformHandle(), command => CommandRequested?.Invoke(this, command),
            () => _policy, address => NavigationBlocked?.Invoke(this, address));
        if (_hardening is not null) _hardening.BrowserEnded += (_, _) => RestartBrowser();
        var pending = _pending;
        _pending = null;
        if (pending is null) return;
        // The first page waits until the scroll bar rules are registered, so it opens with them.
        if (_hardening?.Ready is { IsCompleted: false } ready)
            ready.ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(pending), TaskScheduler.Default);
        else pending();
    }

    void OnAdapterDestroyed(object? sender, WebViewAdapterEventArgs e)
    {
        // The window was hidden: the browser goes and the page with it; it loads again when the window shows.
        _adapterReady = false;
        _loadedSource = null;
        _hardening?.Dispose();
        _hardening = null;
    }

    void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        AppLog.Debug("Navigation to " + e.Request);
        if (_policy.Allows(e.Request)) return;
        e.Cancel = true;
        if (e.Request is { } request && !string.Equals(request.Scheme, "about", StringComparison.OrdinalIgnoreCase))
            NavigationBlocked?.Invoke(this, request);
    }

    void OnNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e)
    {
        // A page never opens windows of its own; the address goes to the header so the owner can open it in the browser.
        e.Handled = true;
        if (e.Request is { } request) NavigationBlocked?.Invoke(this, request);
    }

    void OnWebResourceRequested(object? sender, WebResourceRequestedEventArgs e)
    {
        // Pages may use public CDNs, so nothing is blocked here; the first request to each outside host is written down.
        var uri = e.Request?.Uri;
        if (uri is null || !uri.IsAbsoluteUri || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)) return;
        if (_externalHosts.Add(uri.Host)) AppLog.Info("A page loads resources from " + uri.Host + ".");
    }

    void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        // A navigation the policy cancelled also completes, unsuccessfully. The page the owner left scrolled gets its
        // place back once, when it has loaded (again a little later, for a page that lays itself out after loading).
        _loadedSource = _web?.Source;
        if (_placeWhenLoaded is { } place && _web?.Source is { } shown && shown.Host.StartsWith(place.Host, StringComparison.OrdinalIgnoreCase))
        {
            _placeWhenLoaded = null;
            _ = RunPlaceAsync(place.Script, place.Done);
        }

        if (_scrollWhenLoaded is not { } wanted || _hardening is not { } hardening || _web?.Source is not { } source) return;
        if (!source.Host.StartsWith(wanted.Host, StringComparison.OrdinalIgnoreCase)) return;
        _scrollWhenLoaded = null;
        AppLog.Debug("The page " + source.Host + " is scrolled back to " + wanted.Offset);
        var y = wanted.Offset.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        _ = hardening.RunAsync("window.scrollTo(0," + y + ");setTimeout(function(){window.scrollTo(0," + y + ");},300);");
    }

    public async Task<double?> ReadScrollAsync()
    {
        if (_hardening is not { } hardening || !_adapterReady) return null;
        var result = await hardening.RunAsync("window.scrollY");
        return double.TryParse(result, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)
            ? y
            : null;
    }

    public Task<bool?> ShowPlaceAsync(string artifactId, string? selector, string? text, int? y)
    {
        // The browser may not be there yet (the window was in the tray): then the place waits for the page to load.
        if (_disposed) return Task.FromResult<bool?>(null);
        var host = artifactId.ToLowerInvariant() + ".";
        var script = PlaceScript(selector, text, y);
        var done = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_hardening is not null && _web?.Source is { } source && _loadedSource == source &&
            source.Host.StartsWith(host, StringComparison.OrdinalIgnoreCase))
        {
            _ = RunPlaceAsync(script, done);
        }
        else
        {
            _placeWhenLoaded?.Done.TrySetResult(null);
            _placeWhenLoaded = (host, script, done);
        }

        return done.Task;
    }

    async Task RunPlaceAsync(string script, TaskCompletionSource<bool?> done)
    {
        var result = _hardening is { } hardening ? await hardening.RunAsync(script) : null;
        AppLog.Debug("Place on the page: " + (result ?? "no answer"));
        done.TrySetResult(result switch { "true" => true, "false" => false, _ => null });
    }

    /// <summary>
    /// The script that finds the place (a selector or element id, else the first text node with the text outside scripts
    /// and styles), scrolls it to the middle (again a moment later, for pages that lay themselves out late) and outlines it
    /// in moss for two seconds; without one it scrolls to y. Answers whether the place was found.
    /// </summary>
    internal static string PlaceScript(string? selector, string? text, int? y)
    {
        static string Js(string? value) => value is null ? "null" : System.Text.Json.JsonSerializer.Serialize(value);
        return "(function(sel,text,y){var el=null;" +
               "if(sel){try{el=document.querySelector(sel);}catch(e){}if(!el){el=document.getElementById(sel.replace(/^#/,''));}}" +
               "if(!el&&text){var t=text.toLowerCase();var w=document.createTreeWalker(document.body,NodeFilter.SHOW_TEXT);var n;" +
               "while((n=w.nextNode())){var p=n.parentElement;if(!p||/^(SCRIPT|STYLE|NOSCRIPT|TEMPLATE)$/.test(p.tagName))continue;" +
               "if(n.nodeValue&&n.nodeValue.toLowerCase().indexOf(t)>=0){el=p;break;}}}" +
               "function go(){if(el){el.scrollIntoView({block:'center',behavior:'smooth'});}else if(y!==null){window.scrollTo({top:y,behavior:'smooth'});}}" +
               "go();setTimeout(go,450);" +
               "if(el){var o=el.style.outline,f=el.style.outlineOffset;el.style.outline='3px solid #6FA886';el.style.outlineOffset='4px';" +
               "setTimeout(function(){el.style.outline=o;el.style.outlineOffset=f;},2200);}" +
               "return !!el||(y!==null&&!sel&&!text);})(" + Js(selector) + "," + Js(text) + "," + (y?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null") + ")";
    }

    public void ScrollWhenLoaded(string artifactId, double offset)
    {
        if (offset > 0) _scrollWhenLoaded = (artifactId.ToLowerInvariant() + ".", offset);
    }

    static bool DetectEngine()
    {
        if (!OperatingSystem.IsWindows()) return true;
        try
        {
            return WebViewAdapterInfo.GetAdapterInfo(WebViewAdapterType.WebView2).IsInstalled;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Warn("The WebView2 runtime could not be detected: " + e.Message);
            return true;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hardening?.Dispose();
        _hardening = null;
        _corners?.Dispose();
        _corners = null;
        _keyboard?.Dispose();
        _keyboard = null;
        if (_web is not null)
        {
            _web.EnvironmentRequested -= OnEnvironmentRequested;
            _web.AdapterCreated -= OnAdapterCreated;
            _web.AdapterDestroyed -= OnAdapterDestroyed;
            _web.NavigationStarted -= OnNavigationStarted;
            _web.NewWindowRequested -= OnNewWindowRequested;
            _web.WebResourceRequested -= OnWebResourceRequested;
            _web.NavigationCompleted -= OnNavigationCompleted;
        }
    }
}
