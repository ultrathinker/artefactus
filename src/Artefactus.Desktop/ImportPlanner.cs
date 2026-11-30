using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Artefactus.Desktop;

/// <summary>One file or folder to copy into the store, with the title it gets.</summary>
public sealed record ImportItem(string Path, string Title);

/// <summary>
/// Decides what a drop (or a command line import) brings in: an .html/.htm file or a folder. The title is the page's own
/// &lt;title&gt; when it has one, otherwise the file or folder name. Sources are only read.
/// </summary>
public static partial class ImportPlanner
{
    const int TitleScanBytes = 64 * 1024;

    public static IReadOnlyList<ImportItem> Plan(IEnumerable<string> paths, out IReadOnlyList<string> rejected)
    {
        var items = new List<ImportItem>();
        var refused = new List<string>();
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string path;
            try
            {
                path = System.IO.Path.GetFullPath(raw);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                refused.Add(raw);
                continue;
            }

            if (IsAcceptable(path)) items.Add(new ImportItem(path, GuessTitle(path)));
            else refused.Add(path);
        }

        rejected = refused;
        return items;
    }

    public static bool IsAcceptable(string path)
    {
        if (Directory.Exists(path)) return true;
        if (!File.Exists(path)) return false;
        var extension = System.IO.Path.GetExtension(path);
        return extension.Equals(".html", StringComparison.OrdinalIgnoreCase) || extension.Equals(".htm", StringComparison.OrdinalIgnoreCase);
    }

    public static string GuessTitle(string path)
    {
        var page = path;
        string fallback;
        if (Directory.Exists(path))
        {
            fallback = new DirectoryInfo(path).Name;
            page = System.IO.Path.Combine(path, "index.html");
        }
        else
        {
            fallback = System.IO.Path.GetFileNameWithoutExtension(path);
        }

        return ReadTitle(page) ?? Prettify(fallback);
    }

    static string? ReadTitle(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[Math.Min(TitleScanBytes, (int)Math.Min(stream.Length, int.MaxValue))];
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            var text = Encoding.UTF8.GetString(buffer, 0, read);
            var match = TitleTag().Match(text);
            if (!match.Success) return null;
            var title = WebUtility.HtmlDecode(Whitespace().Replace(match.Groups[1].Value, " ")).Trim();
            return title.Length == 0 ? null : title.Length > 200 ? title[..200] : title;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static string Prettify(string name)
    {
        var text = name.Replace('_', ' ').Replace('-', ' ').Trim();
        text = Whitespace().Replace(text, " ");
        if (text.Length == 0) return "Imported page";
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    [GeneratedRegex("<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex TitleTag();

    [GeneratedRegex("\\s+")]
    private static partial Regex Whitespace();
}
