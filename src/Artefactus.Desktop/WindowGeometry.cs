using System.Runtime.InteropServices;
using Artefactus.Core;
using Avalonia;

namespace Artefactus.Desktop;

/// <summary>
/// Where the main window comes back. The saved size is the size of the window in its normal (not maximized) state; a
/// window that would not fit the work area of its screen is shrunk and centred there, and one that sticks out is moved
/// in, so its edges and title bar can always be reached.
/// </summary>
public static class WindowGeometry
{
    /// <summary>The room the system frame takes around the client area, in logical pixels (borders and title bar).</summary>
    public static readonly Size Frame = new(16, 40);

    /// <summary>The share of the work area a too large window gets when it is shrunk.</summary>
    public const double ShrinkShare = 0.85;

    public sealed record Fitted(PixelPoint Position, double Width, double Height, bool Maximized);

    /// <summary>Fits a saved placement into a work area (physical pixels) shown at <paramref name="scaling"/>.</summary>
    public static Fitted Fit(WindowPlacement saved, PixelRect workArea, double scaling, Size minimum)
    {
        if (scaling <= 0) scaling = 1;
        var maxWidth = Math.Max(minimum.Width, workArea.Width / scaling - Frame.Width);
        var maxHeight = Math.Max(minimum.Height, workArea.Height / scaling - Frame.Height);
        var width = saved.Width;
        var height = saved.Height;
        var fits = width <= maxWidth && height <= maxHeight;
        if (!fits)
        {
            width = Math.Min(width, Math.Round(maxWidth * ShrinkShare));
            height = Math.Min(height, Math.Round(maxHeight * ShrinkShare));
        }

        width = Math.Clamp(width, minimum.Width, maxWidth);
        height = Math.Clamp(height, minimum.Height, maxHeight);

        var outerWidth = (int)Math.Ceiling((width + Frame.Width) * scaling);
        var outerHeight = (int)Math.Ceiling((height + Frame.Height) * scaling);
        PixelPoint position;
        if (!fits)
        {
            position = new PixelPoint(workArea.X + (workArea.Width - outerWidth) / 2, workArea.Y + (workArea.Height - outerHeight) / 2);
        }
        else
        {
            var x = Math.Clamp(saved.X, workArea.X, Math.Max(workArea.X, workArea.Right - outerWidth));
            var y = Math.Clamp(saved.Y, workArea.Y, Math.Max(workArea.Y, workArea.Bottom - outerHeight));
            position = new PixelPoint(x, y);
        }

        return new Fitted(position, width, height, saved.Maximized);
    }

    /// <summary>
    /// The bounds the window returns to when it is not maximized, read from Windows: while the window is maximized its own
    /// Width and Height are those of the screen, so they must not be saved as its size.
    /// </summary>
    public static bool TryNormalBounds(nint hwnd, double scaling, PixelPoint workspaceOrigin, out PixelPoint position, out Size size)
    {
        position = default;
        size = default;
        if (!OperatingSystem.IsWindows() || hwnd == 0 || scaling <= 0) return false;
        try
        {
            var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(hwnd, ref placement) || !GetWindowRect(hwnd, out var window) || !GetClientRect(hwnd, out var client))
                return false;
            var frameWidth = (window.Right - window.Left) - (client.Right - client.Left);
            var frameHeight = (window.Bottom - window.Top) - (client.Bottom - client.Top);
            var normal = placement.rcNormalPosition;
            var width = (normal.Right - normal.Left - frameWidth) / scaling;
            var height = (normal.Bottom - normal.Top - frameHeight) / scaling;
            if (width <= 0 || height <= 0) return false;
            // The normal position is in workspace coordinates: relative to the work area, not to the screen.
            position = new PixelPoint(normal.Left + workspaceOrigin.X, normal.Top + workspaceOrigin.Y);
            size = new Size(Math.Round(width), Math.Round(height));
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetWindowRect(nint hwnd, out RECT rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetClientRect(nint hwnd, out RECT rect);
}
