using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace Artefactus.Desktop;

/// <summary>
/// Paints the title bar Windows draws for a window in the slate of the header panels (docs/palette.md), with light text
/// and the dark caption buttons. Windows 11 honours the colours; older versions keep their own title bar.
/// </summary>
internal static class TitleBar
{
    /// <summary>Slate #262522 as a COLORREF (0x00BBGGRR).</summary>
    const uint Caption = 0x00222526;

    /// <summary>Light text #F4F2EE as a COLORREF.</summary>
    const uint Text = 0x00EEF2F4;

    const int DwmwaUseImmersiveDarkMode = 20;
    const int DwmwaBorderColor = 34;
    const int DwmwaCaptionColor = 35;
    const int DwmwaTextColor = 36;

    /// <summary>Applies the slate title bar to <paramref name="window"/> once it has a native window, and again on each open.</summary>
    public static void Slate(Window window)
    {
        if (!OperatingSystem.IsWindows()) return;
        window.Opened += (_, _) => Apply(window);
        Apply(window);
    }

    static void Apply(Window window)
    {
        if (window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle || handle.Handle == 0) return;
        try
        {
            var dark = 1;
            DwmSetWindowAttribute(handle.Handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
            var caption = Caption;
            DwmSetWindowAttribute(handle.Handle, DwmwaCaptionColor, ref caption, sizeof(uint));
            DwmSetWindowAttribute(handle.Handle, DwmwaBorderColor, ref caption, sizeof(uint));
            var text = Text;
            DwmSetWindowAttribute(handle.Handle, DwmwaTextColor, ref text, sizeof(uint));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // No desktop window manager: the title bar keeps its own colours.
        }
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint window, int attribute, ref uint value, int size);
}
