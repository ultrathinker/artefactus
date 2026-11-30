using System.Text;
using Avalonia.Media;

namespace Artefactus.Desktop;

/// <summary>
/// The card drawn while there is no thumbnail: a calm colour chosen by the project (the title when there is none) and the
/// first letter of the title. The same project always gets the same colour.
/// </summary>
public sealed record PlaceholderArt(Color Background, Color Foreground, string Letter)
{
    // Muted, readable tones that work on both themes.
    static readonly uint[] Palette =
    [
        0xFF3F6FD8, 0xFF2F8F83, 0xFF7A55C7, 0xFFB5652B, 0xFF3C8D3F, 0xFFB0446A, 0xFF4C6A86, 0xFF8A6D2B,
        0xFF2E7DA6, 0xFF6B5FB5, 0xFF9A4F3A, 0xFF4F7F5A,
    ];

    public static PlaceholderArt For(string? project, string? title)
    {
        var key = string.IsNullOrWhiteSpace(project) ? title ?? "" : project!;
        var color = Color.FromUInt32(Palette[StableHash(key.Trim().ToLowerInvariant()) % (uint)Palette.Length]);
        return new PlaceholderArt(color, Colors.White, FirstLetter(title));
    }

    static string FirstLetter(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "?";
        foreach (var rune in title.Trim().EnumerateRunes())
            if (Rune.IsLetterOrDigit(rune)) return rune.ToString().ToUpperInvariant();
        return "?";
    }

    /// <summary>A calm tint of the colour: a pastel on the light theme, a deep shade on the dark one, with a soft diagonal fall.</summary>
    public IBrush BackgroundBrush(bool dark)
    {
        var surface = dark ? Color.FromRgb(0x1D, 0x1E, 0x22) : Colors.White;
        return new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(1, 1, Avalonia.RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Mix(Background, surface, dark ? 0.74 : 0.86), 0),
                new GradientStop(Mix(Background, surface, dark ? 0.62 : 0.74), 1),
            },
        };
    }

    /// <summary>The letter in the colour itself, lightened on the dark theme.</summary>
    public Color LetterColor(bool dark) => dark ? Mix(Background, Colors.White, 0.35) : Mix(Background, Colors.Black, 0.08);

    internal static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    /// <summary>FNV-1a over UTF-8: stable across runs, unlike string.GetHashCode.</summary>
    internal static uint StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            hash ^= b;
            hash *= 16777619u;
        }

        return hash;
    }
}
