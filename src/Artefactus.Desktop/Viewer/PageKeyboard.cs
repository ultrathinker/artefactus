using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Artefactus.Desktop;

/// <summary>
/// Who has the keyboard, the window or the page, told from the messages of the window alone. The page is a native
/// window of its own inside ours, so Windows has two places for the keyboard: our window (everything Avalonia draws) and
/// the page. The rules:
/// <list type="bullet">
/// <item>the page takes the keyboard when it is clicked; the window takes it back when its own content is clicked or a
/// shortcut asks for it (<see cref="Forget"/>) - the title bar is the frame, not content, and takes nothing;</item>
/// <item>when the window is left (another program, minimized) while the page has the keyboard, the page is owed it;</item>
/// <item>coming back pays the debt once the window can be used (not while minimized: the browser refuses the keyboard
/// then), unless the owner came back by a click on the window's own content - that click says where the keyboard goes.</item>
/// </list>
/// </summary>
internal sealed class PageKeyboardState
{
    const uint WmSize = 0x0005;
    const uint WmActivate = 0x0006;
    const uint WmSetFocus = 0x0007;
    const uint WmKillFocus = 0x0008;
    const int WaInactive = 0;
    const int SizeMinimized = 1;

    /// <summary>The keyboard went from the window into the page and has not come back.</summary>
    public bool PageHasKeyboard { get; private set; }

    /// <summary>The page had the keyboard when the window was left and has not got it back yet.</summary>
    public bool Owed { get; private set; }

    public bool Active { get; private set; }

    public bool Minimized { get; private set; }

    /// <summary>The debt can be paid now: the window is in front and not minimized.</summary>
    public bool CanGive => Owed && Active && !Minimized;

    /// <summary>
    /// Takes one message of the top-level window. <paramref name="isInsideWindow"/> tells whether a window handle is a
    /// native child of ours (the page), <paramref name="focusIsInsideWindow"/> whether the keyboard focus is in such a
    /// child right now. True when the keyboard should be given to the page (after the message has been handled).
    /// </summary>
    public bool OnWindowMessage(uint message, nint wParam, Func<nint, bool> isInsideWindow, Func<bool> focusIsInsideWindow)
    {
        switch (message)
        {
            case WmSetFocus:
                PageHasKeyboard = false;
                return false;
            case WmKillFocus:
                // wParam is the window that gets the keyboard (it may be unknown).
                PageHasKeyboard = wParam != 0 && isInsideWindow(wParam);
                return false;
            case WmActivate:
            {
                var how = (int)(wParam & 0xFFFF);
                var minimized = ((wParam >> 16) & 0xFFFF) != 0;
                if (how == WaInactive)
                {
                    Active = false;
                    Owed = PageHasKeyboard || focusIsInsideWindow();
                    return false;
                }

                // Also for an activation by a click: the click itself comes after this message, and when it is on the
                // window's own content the debt is forgotten (Forget) before it is paid.
                Active = true;
                Minimized = minimized;
                return CanGive;
            }
            case WmSize:
                Minimized = (int)wParam == SizeMinimized;
                return CanGive;
            default:
                return false;
        }
    }

    /// <summary>The result of handing the keyboard over: accepted, or refused (the debt stays for the next chance).</summary>
    public void Gave(bool accepted)
    {
        if (!accepted) return;
        Owed = false;
        PageHasKeyboard = true;
    }

    /// <summary>The window took the keyboard on purpose: the page is not owed it.</summary>
    public void Forget() => Owed = false;

    public void Reset()
    {
        PageHasKeyboard = false;
        Owed = false;
        Active = false;
        Minimized = false;
    }
}

/// <summary>
/// Gives the keyboard back to the page after the owner comes back to the window (see <see cref="PageKeyboardState"/>).
/// The application does this itself, with a call that answers with a result code and never throws; the web view control
/// is not focusable for Avalonia, so the library never hands the keyboard over on its own (its own hand-over throws
/// when the window is minimized, which ended the program).
/// </summary>
internal sealed class PageKeyboard : IDisposable
{
    readonly Control _page;
    readonly Func<int?> _give;
    readonly PageKeyboardState _state = new();
    readonly Win32Properties.CustomWndProcHookCallback _hook;
    TopLevel? _top;
    nint _window;
    bool _queued;
    bool _disposed;

    PageKeyboard(Control page, Func<int?> give)
    {
        _page = page;
        _give = give;
        _hook = OnWindowMessage;
        page.AttachedToVisualTree += OnAttached;
        page.DetachedFromVisualTree += OnDetached;
        if (TopLevel.GetTopLevel(page) is not null) OnAttached(null, null!);
    }

    /// <summary>
    /// Watches the window <paramref name="page"/> is in. <paramref name="give"/> hands the keyboard to the page and
    /// answers with the result code of the browser (0 = taken), or null when there is no browser now.
    /// </summary>
    public static PageKeyboard? Attach(Control page, Func<int?> give) => OperatingSystem.IsWindows() ? new PageKeyboard(page, give) : null;

    void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_disposed || _top is not null) return;
        if (TopLevel.GetTopLevel(_page) is not { } top || top.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle) return;
        _top = top;
        _window = handle.Handle;
        _state.Reset();
        Win32Properties.AddWndProcHookCallback(top, _hook);
    }

    void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_top is null) return;
        Win32Properties.RemoveWndProcHookCallback(_top, _hook);
        _top = null;
        _window = 0;
        _state.Reset();
    }

    nint OnWindowMessage(nint window, uint message, nint wParam, nint lParam, ref bool handled)
    {
        if (window != _window) return 0;
        var wasOwed = _state.Owed;
        var give = _state.OnWindowMessage(message, wParam, child => IsChild(window, child), () => FocusIsInside(window));
        if (_state.Owed != wasOwed) AppLog.Debug(_state.Owed ? "The window was left while the page had the keyboard." : "The page is not owed the keyboard any more.");
        if (give) QueueGive();
        return 0;
    }

    static bool FocusIsInside(nint window)
    {
        var focus = GetFocus();
        return focus != 0 && focus != window && IsChild(window, focus);
    }

    /// <summary>After the message is handled and Avalonia has put its own focus back: the browser is asked then.</summary>
    void QueueGive()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _queued = false;
            Give();
        }, DispatcherPriority.Background);
    }

    /// <summary>The window took the keyboard on purpose (a press on its content, a shortcut): nothing is owed.</summary>
    public void Forget()
    {
        if (_state.Owed) AppLog.Debug("The window took the keyboard; the page is not owed it any more.");
        _state.Forget();
    }

    void Give()
    {
        if (_disposed || !_state.CanGive || _window == 0 || IsIconic(_window) || !_page.IsEffectivelyVisible) return;
        // The owner came back by a click into the page: the browser has the keyboard already, and where it is inside
        // the page is the business of that click.
        if (FocusIsInside(_window))
        {
            _state.Gave(true);
            AppLog.Debug("The page has the keyboard already.");
            return;
        }

        var result = _give();
        if (result is null) _state.Forget();
        else _state.Gave(result == 0);
        AppLog.Debug(result switch
        {
            0 => "The keyboard went back to the page.",
            null => "The page was owed the keyboard, but there is no browser now; forgotten.",
            _ => "The browser refused the keyboard (0x" + result.Value.ToString("X8") + "); the page is still owed it.",
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _page.AttachedToVisualTree -= OnAttached;
        _page.DetachedFromVisualTree -= OnDetached;
        OnDetached(null, null!);
    }

    [DllImport("user32.dll")]
    static extern nint GetFocus();

    [DllImport("user32.dll")]
    static extern bool IsChild(nint parent, nint window);

    [DllImport("user32.dll")]
    static extern bool IsIconic(nint window);
}
