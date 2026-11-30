using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Artefactus.Desktop;

/// <summary>
/// The icon pack as the windows and the tray use it: a PNG of the requested size, the window icon and the unread badge. The
/// pack files are only read; the badge is drawn onto a copy in memory, so replacing the PNGs in Assets changes every icon.
/// The tray has pictures of its own (Assets/tray-*.png): a simpler drawing made for 16 to 32 pixels.
/// </summary>
internal static class IconAssets
{
    /// <summary>The sizes of the tray pictures in Assets.</summary>
    internal static readonly int[] TraySizes = [16, 20, 24, 28, 32, 40, 48, 64];

    internal const int FallbackTraySize = 32;

    /// <summary>
    /// The tray picture for the display scale: the tray shows 16 points, so 16 at 100 %, 28 at 175 %, 32 at 200 %; when no
    /// picture has exactly that size, the next larger one.
    /// </summary>
    internal static int TraySize(double? scaling)
    {
        if (scaling is not { } value || value <= 0 || double.IsNaN(value) || double.IsInfinity(value)) return FallbackTraySize;
        var wanted = (int)Math.Round(16 * value);
        foreach (var size in TraySizes)
            if (size >= wanted) return size;
        return TraySizes[^1];
    }

    internal static Bitmap Load(int size) => Open("app-", size);

    internal static Bitmap LoadTray(int size) => Open("tray-", size);

    static Bitmap Open(string prefix, int size)
    {
        var uri = string.Concat("avares://Artefactus/Assets/", prefix, size.ToString(CultureInfo.InvariantCulture), ".png");
        using var stream = AssetLoader.Open(new Uri(uri));
        return new Bitmap(stream);
    }

    internal static WindowIcon CreateWindowIcon(int size = 256) => new(Load(size));

    /// <summary>
    /// A copy of <paramref name="plain"/> with a small red dot in its top-right corner, like the unread mark of a phone app;
    /// the corner is empty in the drawing, so the windows and their bars stay visible.
    /// </summary>
    internal static RenderTargetBitmap WithUnreadBadge(Bitmap plain)
    {
        var size = plain.PixelSize;
        var unit = size.Width / 32.0;
        var radius = 4.2 * unit;
        var center = new Point(size.Width - radius - 0.4 * unit, radius + 0.4 * unit);
        var badge = new RenderTargetBitmap(size, new Vector(96, 96));
        using (var context = badge.CreateDrawingContext())
        {
            context.DrawImage(plain, new Rect(0, 0, size.Width, size.Height));
            context.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)), new Pen(Brushes.White, Math.Max(1, 1.2 * unit)),
                center, radius, radius);
        }

        return badge;
    }
}
