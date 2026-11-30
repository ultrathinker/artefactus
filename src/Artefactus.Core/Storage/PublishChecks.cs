using System.Text;
using System.Text.RegularExpressions;

namespace Artefactus.Core.Storage;

/// <summary>
/// Best-effort checks of a version before it is published. They never refuse: they return warnings the agent can act on
/// (no title, file:// links, absolute drive paths, scripts from unknown hosts, broken relative links, size).
/// </summary>
internal static class PublishChecks
{
    /// <summary>Hosts external scripts may come from; anything else gets a warning (the viewer may run offline).</summary>
    public static readonly string[] ScriptHosts = ["cdnjs.cloudflare.com", "cdn.jsdelivr.net", "unpkg.com"];

    const int MaxScannedBytes = 2 * 1024 * 1024;
    const int MaxScannedFiles = 200;
    const int MaxBrokenLinks = 10;

    static readonly RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;
    static readonly Regex Title = new(@"<title\b[^>]*>(?<t>[^<]*)</title>", Options);
    static readonly Regex FileUrl = new(@"file:/", Options);
    static readonly Regex DrivePath = new(@"(?:\b(?:src|href|poster|data|action)\s*=\s*[""']?\s*|url\(\s*[""']?\s*)(?<p>[A-Za-z]:[\\/][^""'\s>)]*)", Options);
    static readonly Regex ScriptSrc = new(@"<script\b[^>]*?\bsrc\s*=\s*(?:""(?<u>[^""]*)""|'(?<u>[^']*)'|(?<u>[^\s>]+))", Options);
    static readonly Regex Link = new(@"\b(?:src|href|poster)\s*=\s*(?:""(?<u>[^""]*)""|'(?<u>[^']*)')", Options);
    static readonly Regex CssUrl = new(@"url\(\s*(?:""(?<u>[^""]*)""|'(?<u>[^']*)'|(?<u>[^)\s]*))\s*\)", Options);
    static readonly Regex Scheme = new(@"^[a-z][a-z0-9+.-]*:", Options);
    static readonly Regex ScriptBody = new(@"(?<open><script\b[^>]*>).*?</script\s*>", Options | RegexOptions.Singleline);
    static readonly Regex Comment = new(@"<!--.*?-->", Options | RegexOptions.Singleline);

    public static List<string> Run(string folder, FileManifest manifest, string entry)
    {
        var warnings = new List<string>();
        var entryText = ReadText(folder, entry);
        if (entryText is not null)
        {
            var title = Title.Match(entryText);
            if (!title.Success || string.IsNullOrWhiteSpace(title.Groups["t"].Value))
                warnings.Add($"{entry} has no <title>; add one so the feed and the browser show a good name.");
        }

        var fileUrls = new List<string>();
        var drivePaths = new List<string>();
        var foreignScripts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var broken = new List<string>();
        var scanned = 0;

        foreach (var file in manifest.Files)
        {
            var extension = Path.GetExtension(file.Path).ToLowerInvariant();
            var isHtml = extension is ".html" or ".htm";
            var isCss = extension == ".css";
            if (!isHtml && !isCss) continue;
            if (++scanned > MaxScannedFiles) break;
            var text = ReadText(folder, file.Path);
            if (text is null) continue;

            if (FileUrl.IsMatch(text)) fileUrls.Add(file.Path);
            if (DrivePath.IsMatch(text)) drivePaths.Add(file.Path);

            if (isHtml)
            {
                foreach (Match match in ScriptSrc.Matches(text))
                {
                    var host = ExternalHost(match.Groups["u"].Value);
                    if (host is not null && !ScriptHosts.Contains(host, StringComparer.OrdinalIgnoreCase)) foreignScripts.Add(host);
                }

                // Links are read from the markup only: code in inline scripts and comments builds URLs at run time.
                var markup = ScriptBody.Replace(Comment.Replace(text, string.Empty), m => m.Groups["open"].Value + "</script>");
                foreach (Match match in Link.Matches(markup)) CheckLink(file.Path, match.Groups["u"].Value, manifest, broken);
                foreach (Match match in CssUrl.Matches(markup)) CheckLink(file.Path, match.Groups["u"].Value, manifest, broken);
            }
            else
            {
                foreach (Match match in CssUrl.Matches(text)) CheckLink(file.Path, match.Groups["u"].Value, manifest, broken);
            }
        }

        if (fileUrls.Count > 0)
            warnings.Add($"file:// links in {Join(fileUrls)} do not work in the viewer; copy those files into the artifact and link them relatively.");
        if (drivePaths.Count > 0)
            warnings.Add($"Absolute drive paths (like C:\\...) in {Join(drivePaths)} do not work in the viewer; use relative paths.");
        if (foreignScripts.Count > 0)
            warnings.Add($"Scripts load from {string.Join(", ", foreignScripts)}; prefer cdnjs.cloudflare.com, cdn.jsdelivr.net, unpkg.com or /_kit/ files, or inline the script.");
        if (broken.Count > 0)
        {
            var shown = broken.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var text = string.Join("; ", shown.Take(MaxBrokenLinks));
            if (shown.Count > MaxBrokenLinks) text += $"; and {shown.Count - MaxBrokenLinks} more";
            warnings.Add($"Relative links point to missing files: {text}.");
        }

        if (manifest.TotalBytes > StoreLimits.LargeArtifactBytes)
            warnings.Add($"The artifact is large ({manifest.TotalBytes / (1024 * 1024)} MB); keep it under {StoreLimits.LargeArtifactBytes / (1024 * 1024)} MB when you can.");

        return warnings;
    }

    static string Join(List<string> files) => files.Count <= 3 ? string.Join(", ", files) : string.Join(", ", files.Take(3)) + $" and {files.Count - 3} more";

    static string? ExternalHost(string url)
    {
        url = url.Trim();
        if (url.StartsWith("//", StringComparison.Ordinal)) url = "https:" + url;
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return null;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : null;
    }

    static void CheckLink(string fromFile, string raw, FileManifest manifest, List<string> broken)
    {
        var url = raw.Trim();
        if (url.Length == 0 || url.StartsWith('#') || url.StartsWith("//", StringComparison.Ordinal) || Scheme.IsMatch(url)) return;
        if (url.Contains("{{", StringComparison.Ordinal) || url.Contains("${", StringComparison.Ordinal) || url.Contains('`')) return;
        if (url.StartsWith(ContentUrls.KitPrefix, StringComparison.OrdinalIgnoreCase)) return;

        var cut = url.IndexOfAny(['?', '#']);
        if (cut >= 0) url = url[..cut];
        if (url.Length == 0) return;
        string decoded;
        try
        {
            decoded = Uri.UnescapeDataString(url);
        }
        catch (UriFormatException)
        {
            return;
        }

        var segments = new List<string>();
        if (!decoded.StartsWith('/'))
        {
            var folder = Path.GetDirectoryName(fromFile.Replace('/', Path.DirectorySeparatorChar))?.Replace(Path.DirectorySeparatorChar, '/');
            if (!string.IsNullOrEmpty(folder)) segments.AddRange(folder.Split('/'));
        }

        foreach (var part in decoded.Replace('\\', '/').Split('/'))
        {
            if (part.Length == 0 || part == ".") continue;
            if (part == "..")
            {
                if (segments.Count == 0)
                {
                    broken.Add($"{raw} (in {fromFile}, leaves the artifact)");
                    return;
                }

                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments.Add(part);
        }

        var target = string.Join('/', segments);
        if (target.Length == 0 || decoded.EndsWith('/')) target = target.Length == 0 ? "index.html" : target + "/index.html";
        if (!manifest.Contains(target)) broken.Add($"{raw} (in {fromFile})");
    }

    static string? ReadText(string folder, string relative)
    {
        var path = PathRules.Resolve(folder, relative);
        if (path is null || !File.Exists(path)) return null;
        try
        {
            using var stream = FileManifest.OpenShared(path);
            var length = (int)Math.Min(stream.Length, MaxScannedBytes);
            var buffer = new byte[length];
            stream.ReadExactly(buffer, 0, length);
            return Encoding.UTF8.GetString(buffer);
        }
        catch (IOException)
        {
            return null;
        }
    }
}
