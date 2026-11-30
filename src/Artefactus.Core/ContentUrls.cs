namespace Artefactus.Core;

/// <summary>
/// Addresses of the loopback content server. Every artifact gets its own origin, http://&lt;id&gt;.localhost:&lt;port&gt;/,
/// and every stored version its own, http://&lt;id&gt;-v&lt;n&gt;.localhost:&lt;port&gt;/, so the scripts of one artifact cannot
/// read the storage of another. Ids are ULIDs; host names use them in lower case.
/// </summary>
public static class ContentUrls
{
    public const string KitPrefix = "/_kit/";

    public static string For(string id, int? version, string entry, int port)
    {
        var host = version is { } v ? $"{id.ToLowerInvariant()}-v{v}" : id.ToLowerInvariant();
        var path = string.Join('/', entry.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));
        return $"http://{host}.localhost:{port}/{path}";
    }

    /// <summary>Parses the Host header of a content request. Returns false for anything that is not an artifact host.</summary>
    public static bool TryParseHost(string host, out string id, out int? version)
    {
        id = "";
        version = null;
        if (string.IsNullOrEmpty(host)) return false;
        var name = host;
        var colon = name.LastIndexOf(':');
        if (colon >= 0) name = name[..colon];
        const string suffix = ".localhost";
        if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return false;
        var label = name[..^suffix.Length];
        if (label.Length == 0 || label.Contains('.')) return false;
        var dash = label.IndexOf("-v", StringComparison.OrdinalIgnoreCase);
        if (dash >= 0)
        {
            if (!int.TryParse(label[(dash + 2)..], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var n) || n <= 0)
                return false;
            version = n;
            label = label[..dash];
        }
        if (label.Length != 26) return false;
        foreach (var c in label)
            if (!char.IsAsciiLetterOrDigit(c)) return false;
        id = label.ToUpperInvariant();
        return true;
    }
}
