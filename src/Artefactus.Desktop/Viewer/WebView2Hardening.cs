using System.Runtime.InteropServices;
using Avalonia.Platform;
using Microsoft.Web.WebView2.Core;

namespace Artefactus.Desktop;

/// <summary>
/// What an artifact page must not do in the window, enforced on the WebView2 behind <c>NativeWebView</c>: no JavaScript
/// dialogs (alert/confirm/prompt return at once), no downloads, no permissions (camera, location, notifications...), no
/// status bar, no dev tools, no context menu, no browser shortcuts (print, find, reload, zoom), no autofill, no files
/// dropped onto the page, and no foreign document in a frame: the navigation policy covers child frames at any depth, not
/// only the main frame NativeWebView reports. The window shortcuts still work while the page has the keyboard, because
/// the controller raises AcceleratorKeyPressed for every accelerator key whatever the browser-key setting says.
/// Created from the raw pointers Avalonia exposes once its adapter exists.
/// </summary>
internal sealed class WebView2Hardening : IDisposable
{
    const int VkControl = 0x11;
    const int VkMenu = 0x12;
    const int VkShift = 0x10;
    const uint VkF = 0x46;
    const uint VkF6 = 0x75;
    const uint VkF11 = 0x7A;
    const uint VkUp = 0x26;
    const uint VkDown = 0x28;

    readonly CoreWebView2 _core;
    readonly ControllerHooks? _hooks;
    readonly Action<ViewerCommand> _command;
    readonly Func<NavigationPolicy> _policy;
    readonly Action<Uri> _blocked;

    WebView2Hardening(CoreWebView2 core, nint controller, Action<ViewerCommand> command, Func<NavigationPolicy> policy,
        Action<Uri> blocked)
    {
        _core = core;
        _command = command;
        _policy = policy;
        _blocked = blocked;
        var settings = core.Settings;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        // The window is always light: pages that follow the system scheme follow the window instead, and the engine draws
        // its own scroll bars light, not black.
        try
        {
            core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Light;
        }
        catch (Exception e) when (e is COMException or NotImplementedException or InvalidCastException)
        {
            AppLog.Warn("The colour scheme of the pages could not be set: " + e.Message);
        }

        // The scroll bars of a page in the colours of the application (docs/palette.md), unless the page styles its own:
        // the rules go first in the head, so any rule of the page wins.
        // The first page waits for this (Ready); a page already loaded gets the rules once it has loaded.
        Ready = core.AddScriptToExecuteOnDocumentCreatedAsync(ScrollBarScript);
        core.NavigationCompleted += OnNavigationCompleted;
        core.DownloadStarting += OnDownloadStarting;
        core.PermissionRequested += OnPermissionRequested;
        core.ScriptDialogOpening += OnScriptDialogOpening;
        core.FrameNavigationStarting += OnFrameNavigationStarting;
        core.ProcessFailed += OnProcessFailed;
        // Frames inside frames: every document request passes the same policy, so no nesting depth escapes it.
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Document);
        core.WebResourceRequested += OnWebResourceRequested;
        _hooks = ControllerHooks.TryAttach(controller, OnAccelerator);
    }

    /// <summary>The scroll bar of the application drawn with CSS: a slim warm-grey thumb on a clear track.</summary>
    internal const string ScrollBarCss =
        "::-webkit-scrollbar{width:10px;height:10px;background:transparent}" +
        "::-webkit-scrollbar-track,::-webkit-scrollbar-corner{background:transparent}" +
        "::-webkit-scrollbar-track:vertical{margin:18px 0}::-webkit-scrollbar-track:horizontal{margin:0 18px}" +
        "::-webkit-scrollbar-thumb{background:#BBB7AF;border:2px solid transparent;background-clip:padding-box;border-radius:5px}" +
        "::-webkit-scrollbar-thumb:hover{background:#98948B;border:2px solid transparent;background-clip:padding-box}" +
        "::-webkit-scrollbar-thumb:active{background:#66635D;border:2px solid transparent;background-clip:padding-box}" +
        "::-webkit-scrollbar-button{display:none;width:0;height:0}";

    const string ScrollBarScript =
        "(function(){var css='" + ScrollBarCss + "';" +
        "function add(){if(document.querySelector('style[data-artefactus=scrollbars]'))return true;" +
        "var h=document.head||document.documentElement;if(!h)return false;" +
        "var s=document.createElement('style');s.setAttribute('data-artefactus','scrollbars');s.textContent=css;" +
        "h.insertBefore(s,h.firstChild);return true;}" +
        "if(!add())document.addEventListener('readystatechange',function f(){if(add())document.removeEventListener('readystatechange',f);});})();";

    /// <summary>Hands the keyboard to the page; the result code of the browser (0 = taken), null without a controller.</summary>
    public int? GiveKeyboard() => _hooks?.MoveFocus();

    /// <summary>Runs a script in the shown page and returns its result as JSON; null when the page is gone.</summary>
    public async Task<string?> RunAsync(string script)
    {
        try
        {
            return await _core.ExecuteScriptAsync(script);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>Completes when the scroll bar rules are registered for every new document.</summary>
    public Task Ready { get; } = Task.CompletedTask;

    void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        try
        {
            _ = _core.ExecuteScriptAsync(ScrollBarScript);
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            // The page went away.
        }
    }

    /// <summary>
    /// Hardens the web view behind <paramref name="handle"/>; null when it is not a WebView2 or the wrapper fails.
    /// <paramref name="policy"/> is read at each navigation (it follows the shown artifact); <paramref name="blocked"/> gets
    /// the address of a stopped frame document for the header line.
    /// </summary>
    public static WebView2Hardening? TryAttach(IPlatformHandle? handle, Action<ViewerCommand> command, Func<NavigationPolicy> policy,
        Action<Uri> blocked)
    {
        if (!OperatingSystem.IsWindows() || handle is not IWindowsWebView2PlatformHandle webView2 || webView2.CoreWebView2 == 0)
            return null;
        try
        {
            var core = CoreWebView2.CreateFromComICoreWebView2(webView2.CoreWebView2);
            return new WebView2Hardening(core, webView2.CoreWebView2Controller, command, policy, blocked);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or NotSupportedException or ArgumentException
                                      or InvalidCastException)
        {
            AppLog.Error("The web view could not be locked down; pages run with the engine defaults.", e);
            return null;
        }
    }

    /// <summary>The whole browser behind the web view ended: the web view is dead and must be made again.</summary>
    public event EventHandler? BrowserEnded;

    /// <summary>
    /// The page runs in processes of the browser, apart from the program: when one of them ends or hangs, the program
    /// itself is unharmed. The process that draws the page is started again by loading the page again; when the whole
    /// browser ended, the owner of this object makes a new web view.
    /// </summary>
    void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        var kind = e.ProcessFailedKind;
        AppLog.Warn("A process of the page's browser failed: " + kind + ".");
        try
        {
            switch (kind)
            {
                case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => BrowserEnded?.Invoke(this, EventArgs.Empty));
                    break;
                case CoreWebView2ProcessFailedKind.RenderProcessExited:
                case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                    _core.Reload();
                    AppLog.Info("The page was loaded again.");
                    break;
            }
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or ObjectDisposedException)
        {
            AppLog.Warn("The page could not be loaded again: " + error.Message);
        }
    }

    void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        e.Cancel = true;
        e.Handled = true;
        AppLog.Info("A page tried to download a file; the download was cancelled.");
    }

    void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        e.State = CoreWebView2PermissionState.Deny;
        AppLog.Info("A page asked for a permission (" + e.PermissionKind + "); it was denied.");
    }

    static void OnScriptDialogOpening(object? sender, CoreWebView2ScriptDialogOpeningEventArgs e)
    {
        // Without accepting, alert returns, confirm returns false and prompt returns null.
    }

    void OnFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var address) || _policy().AllowsFrame(address)) return;
        e.Cancel = true;
        Report(address);
    }

    void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (e.ResourceContext != CoreWebView2WebResourceContext.Document) return;
        if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var address) || _policy().AllowsFrame(address)) return;
        e.Response = _core.Environment.CreateWebResourceResponse(null, 403, "Blocked by Artefactus", "Content-Type: text/plain");
        Report(address);
    }

    void Report(Uri address)
    {
        AppLog.Info("A page tried to load a document from " + address.Host + " in a frame; it was stopped.");
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _blocked(address));
    }

    bool OnAccelerator(int kind, uint key)
    {
        // 0 = key down, 2 = system key down (with Alt).
        if (kind != 0 && kind != 2) return false;
        var ctrl = IsDown(VkControl);
        var alt = IsDown(VkMenu);
        var shift = IsDown(VkShift);
        ViewerCommand? command = key switch
        {
            VkF when ctrl && !alt && !shift => ViewerCommand.Search,
            VkF6 when !ctrl && !alt => ViewerCommand.FocusFeed,
            VkF11 when !ctrl && !alt && !shift => ViewerCommand.FullScreen,
            VkUp when alt && !ctrl => ViewerCommand.Previous,
            VkDown when alt && !ctrl => ViewerCommand.Next,
            _ => null,
        };
        if (command is not { } found) return false;
        // The window acts after the key event returns: changing the focus inside the engine's callback is not safe.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _command(found));
        return true;
    }

    static bool IsDown(int virtualKey) => (GetKeyState(virtualKey) & 0x8000) != 0;

    [DllImport("user32.dll")]
    static extern short GetKeyState(int virtualKey);

    public void Dispose()
    {
        try
        {
            _core.NavigationCompleted -= OnNavigationCompleted;
            _core.DownloadStarting -= OnDownloadStarting;
            _core.PermissionRequested -= OnPermissionRequested;
            _core.ScriptDialogOpening -= OnScriptDialogOpening;
            _core.FrameNavigationStarting -= OnFrameNavigationStarting;
            _core.ProcessFailed -= OnProcessFailed;
            _core.WebResourceRequested -= OnWebResourceRequested;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or ObjectDisposedException)
        {
            // The web view is already gone.
        }

        _hooks?.Dispose();
    }
}
