using System.Runtime.InteropServices;

namespace Artefactus.Desktop;

/// <summary>
/// Brings a window in front of the others when the request comes from outside (an agent through MCP), not from a click:
/// Windows lets only the foreground program take the foreground, so for a moment the input of the foreground thread is
/// shared with ours.
/// </summary>
internal static class ForegroundWindow
{
    const int SwRestore = 9;

    public static void Bring(nint window)
    {
        if (!OperatingSystem.IsWindows() || window == 0) return;
        try
        {
            if (IsIconic(window)) ShowWindow(window, SwRestore);
            var foreground = GetForegroundWindow();
            if (foreground == window) return;
            var theirs = foreground == 0 ? 0u : GetWindowThreadProcessId(foreground, 0);
            var ours = GetCurrentThreadId();
            var attached = theirs != 0 && theirs != ours && AttachThreadInput(ours, theirs, true);
            try
            {
                BringWindowToTop(window);
                SetForegroundWindow(window);
            }
            finally
            {
                if (attached) AttachThreadInput(ours, theirs, false);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not on a desktop with these functions: Activate alone does what it can.
        }
    }

    [DllImport("user32.dll")]
    static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint window, nint processId);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    static extern bool AttachThreadInput(uint attach, uint attachTo, bool on);

    [DllImport("user32.dll")]
    static extern bool BringWindowToTop(nint window);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(nint window);
}
