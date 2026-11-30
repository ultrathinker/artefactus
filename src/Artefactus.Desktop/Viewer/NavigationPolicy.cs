namespace Artefactus.Desktop;

/// <summary>
/// Which top-level navigations the web view may follow. An artifact is a page from a stranger: it may load scripts and
/// pictures from anywhere, but it may only navigate inside its own origins (the live one and its version hosts on the content
/// port). Everything else is stopped and offered for the owner's browser instead.
/// </summary>
public sealed class NavigationPolicy
{
    readonly string? _id;
    readonly int _port;
    readonly bool _allowInlineDocuments;

    NavigationPolicy(string? id, int port, bool allowInlineDocuments)
    {
        _id = id?.ToLowerInvariant();
        _port = port;
        _allowInlineDocuments = allowInlineDocuments;
    }

    /// <summary>Nothing is shown: only about:blank.</summary>
    public static NavigationPolicy Nothing { get; } = new(null, 0, false);

    public static NavigationPolicy ForArtifact(string id, int port) => new(id, port, false);

    /// <summary>A style template shown from a string: the inline document itself and about:blank.</summary>
    public static NavigationPolicy ForTemplatePreview() => new(null, 0, true);

    /// <summary>
    /// Whether a frame inside the page (an iframe at any depth) may load this document. Besides the artifact's own origins,
    /// documents the page makes itself are fine: about:blank and about:srcdoc, data: and blob: documents of its own origin.
    /// A document from anywhere else is stopped, so a stranger's page never lives inside the window.
    /// </summary>
    public bool AllowsFrame(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri) return false;
        if (uri.Scheme is "about" or "data") return true;
        if (uri.Scheme == "blob")
        {
            // blob:http://<id>.localhost:<port>/<uuid> belongs to the origin written after "blob:".
            var inner = uri.OriginalString.Length > 5 ? uri.OriginalString[5..] : "";
            return Uri.TryCreate(inner, UriKind.Absolute, out var origin) && Allows(origin);
        }

        return Allows(uri);
    }

    public bool Allows(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri) return false;
        if (string.Equals(uri.AbsoluteUri, "about:blank", StringComparison.OrdinalIgnoreCase)) return true;
        if (_allowInlineDocuments && (uri.Scheme == "data" || uri.Scheme == "about")) return true;
        if (_id is null || uri.Scheme != Uri.UriSchemeHttp || uri.Port != _port) return false;
        if (!uri.UserInfo.Equals("", StringComparison.Ordinal)) return false;

        var host = uri.Host.ToLowerInvariant();
        const string suffix = ".localhost";
        if (!host.EndsWith(suffix, StringComparison.Ordinal)) return false;
        var label = host[..^suffix.Length];
        if (label == _id) return true;
        if (!label.StartsWith(_id + "-v", StringComparison.Ordinal)) return false;
        var number = label[(_id.Length + 2)..];
        return number.Length is > 0 and <= 9 && number.All(char.IsAsciiDigit) && number[0] != '0';
    }
}
