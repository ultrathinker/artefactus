using Avalonia;
using Avalonia.Media.Imaging;

namespace Artefactus.Desktop;

/// <summary>Blank detection and scaling with Avalonia's Skia bitmaps (no extra imaging library).</summary>
public sealed class AvaloniaThumbnailImaging : IThumbnailImaging
{
    /// <summary>How far (per channel, 0-255) a pixel may be from the first one and still count as the same colour.</summary>
    const int Tolerance = 10;

    /// <summary>The share of sampled pixels that must differ for the page to count as drawn.</summary>
    const double DrawnShare = 0.01;

    public unsafe bool IsMostlyBlank(string png)
    {
        using var bitmap = new Bitmap(png);
        var size = bitmap.PixelSize;
        if (size.Width <= 0 || size.Height <= 0) return true;
        var stride = size.Width * 4;
        var buffer = new byte[stride * size.Height];
        fixed (byte* pointer = buffer)
            bitmap.CopyPixels(new PixelRect(size), (nint)pointer, buffer.Length, stride);

        const int columns = 64;
        const int rows = 40;
        int b0 = buffer[0], g0 = buffer[1], r0 = buffer[2];
        var differing = 0;
        for (var row = 0; row < rows; row++)
        {
            var y = (int)((row + 0.5) * size.Height / rows);
            for (var column = 0; column < columns; column++)
            {
                var x = (int)((column + 0.5) * size.Width / columns);
                var i = y * stride + x * 4;
                if (Math.Abs(buffer[i] - b0) > Tolerance || Math.Abs(buffer[i + 1] - g0) > Tolerance ||
                    Math.Abs(buffer[i + 2] - r0) > Tolerance)
                    differing++;
            }
        }

        return differing < columns * rows * DrawnShare;
    }

    public unsafe void Scale(string sourcePng, string targetPng, int width, int height)
    {
        using var source = new Bitmap(sourcePng);
        var size = source.PixelSize;
        // Scale to the thumbnail width keeping the aspect; a page taller than 16:10 keeps its top part.
        var scaledHeight = Math.Max(1, (int)Math.Round((double)width * size.Height / size.Width));
        using var scaled = source.CreateScaledBitmap(new PixelSize(width, scaledHeight), BitmapInterpolationMode.HighQuality);
        if (scaledHeight == height)
        {
            scaled.Save(targetPng);
            return;
        }

        using var target = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888,
            Avalonia.Platform.AlphaFormat.Premul);
        using (var frame = target.Lock())
        {
            var rows = Math.Min(height, scaledHeight);
            var stride = frame.RowBytes;
            var bytes = new Span<byte>((void*)frame.Address, stride * height);
            bytes.Fill(0xFF);
            scaled.CopyPixels(new PixelRect(0, 0, width, rows), frame.Address, stride * rows, stride);
        }

        target.Save(targetPng);
    }
}
