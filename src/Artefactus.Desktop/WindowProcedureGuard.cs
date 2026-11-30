using System.Runtime.InteropServices;
using System.Text;

namespace Artefactus.Desktop;

/// <summary>
/// A firewall around the window procedures of one thread. Avalonia handles a click, a key, an activation or a resize
/// right inside the window procedure, with nothing that catches an error: an exception there ends the program - at once
/// when Windows itself called the procedure (activation, sizing: the exception cannot pass the system), through the
/// message loop otherwise. This guard puts its own procedure in front of every window of the thread whose class it is
/// asked to guard (a classic subclass, installed when the window is created), calls the real one inside a try, and
/// reports what it catches; the message then simply returns 0 and the program goes on.
/// </summary>
internal sealed class WindowProcedureGuard : IDisposable
{
    delegate nint WindowProcedure(nint window, uint message, nint wParam, nint lParam);

    delegate nint HookProcedure(int code, nint wParam, nint lParam);

    delegate bool EnumProcedure(nint window, nint lParam);

    const int WhCbt = 5;
    const int HcbtCreateWnd = 3;
    const int GwlpWndProc = -4;
    const uint WmNcDestroy = 0x0082;
    static readonly nint HwndMessage = -3;

    readonly Func<string, bool> _guards;
    readonly Action<Exception, uint> _report;
    readonly WindowProcedure _guarded;
    readonly nint _guardedPointer;
    readonly HookProcedure _onCreate;
    readonly Dictionary<nint, nint> _previous = [];
    readonly object _gate = new();
    readonly uint _thread;
    nint _hook;

    WindowProcedureGuard(Func<string, bool> guards, Action<Exception, uint> report)
    {
        _guards = guards;
        _report = report;
        // The delegates live as long as the guard: Windows holds only their addresses.
        _guarded = Guarded;
        _guardedPointer = Marshal.GetFunctionPointerForDelegate(_guarded);
        _onCreate = OnWindowEvent;
        _thread = GetCurrentThreadId();
    }

    /// <summary>The windows guarded now (tests).</summary>
    internal int Count
    {
        get
        {
            lock (_gate) return _previous.Count;
        }
    }

    /// <summary>
    /// Guards the windows of the calling thread whose class name <paramref name="guards"/> accepts: those that exist and
    /// every one created later. <paramref name="report"/> gets each caught exception with the message it came from; it
    /// must not throw. Null when the hook could not be set (not a Windows desktop).
    /// </summary>
    public static WindowProcedureGuard? Install(Func<string, bool> guards, Action<Exception, uint> report)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var guard = new WindowProcedureGuard(guards, report);
        try
        {
            guard._hook = SetWindowsHookEx(WhCbt, guard._onCreate, 0, guard._thread);
            if (guard._hook == 0) return null;
            guard.GuardExisting();
            return guard;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    void GuardExisting()
    {
        EnumProcedure each = (window, _) =>
        {
            TryGuard(window);
            return true;
        };
        EnumThreadWindows(_thread, each, 0);
        GC.KeepAlive(each);
        // Message-only windows are not among the thread's top-level windows.
        for (var window = FindWindowEx(HwndMessage, 0, null, null); window != 0; window = FindWindowEx(HwndMessage, window, null, null))
            if (GetWindowThreadProcessId(window, out _) == _thread) TryGuard(window);
    }

    /// <summary>The system tells of every window the thread creates, before the window gets its first message.</summary>
    nint OnWindowEvent(int code, nint wParam, nint lParam)
    {
        if (code == HcbtCreateWnd)
        {
            try
            {
                TryGuard(wParam);
            }
            catch (Exception e)
            {
                Report(e, 0);
            }
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }

    bool TryGuard(nint window)
    {
        if (window == 0 || !_guards(ClassName(window))) return false;
        lock (_gate)
        {
            if (_previous.ContainsKey(window) || GetWindowLongPtr(window, GwlpWndProc) == _guardedPointer) return false;
            var previous = SetWindowLongPtr(window, GwlpWndProc, _guardedPointer);
            if (previous == 0) return false;
            _previous[window] = previous;
            return true;
        }
    }

    nint Guarded(nint window, uint message, nint wParam, nint lParam)
    {
        nint previous;
        lock (_gate) _previous.TryGetValue(window, out previous);
        try
        {
            return previous != 0
                ? CallWindowProc(previous, window, message, wParam, lParam)
                : DefWindowProc(window, message, wParam, lParam);
        }
        catch (Exception e)
        {
            Report(e, message);
            return 0;
        }
        finally
        {
            // The last message of a window: its handle may be given to another window afterwards.
            if (message == WmNcDestroy)
                lock (_gate) _previous.Remove(window);
        }
    }

    void Report(Exception error, uint message)
    {
        try
        {
            _report(error, message);
        }
        catch
        {
            // Reporting must never be the thing that ends the program.
        }
    }

    static string ClassName(nint window)
    {
        var buffer = new StringBuilder(256);
        return GetClassName(window, buffer, buffer.Capacity) > 0 ? buffer.ToString() : string.Empty;
    }

    /// <summary>Takes the guard off: the windows that still exist get their own procedures back.</summary>
    public void Dispose()
    {
        if (_hook != 0)
        {
            UnhookWindowsHookEx(_hook);
            _hook = 0;
        }

        lock (_gate)
        {
            foreach (var (window, previous) in _previous)
                if (IsWindow(window) && GetWindowLongPtr(window, GwlpWndProc) == _guardedPointer)
                    SetWindowLongPtr(window, GwlpWndProc, previous);
            _previous.Clear();
        }
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    static extern nint SetWindowsHookEx(int kind, HookProcedure procedure, nint module, uint thread);

    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    static extern nint CallWindowProc(nint previous, nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    static extern nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern nint GetWindowLongPtr(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern nint SetWindowLongPtr(nint window, int index, nint value);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    static extern int GetClassName(nint window, StringBuilder name, int capacity);

    [DllImport("user32.dll")]
    static extern bool EnumThreadWindows(uint thread, EnumProcedure each, nint lParam);

    [DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode)]
    static extern nint FindWindowEx(nint parent, nint after, string? className, string? title);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll")]
    static extern bool IsWindow(nint window);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();
}
