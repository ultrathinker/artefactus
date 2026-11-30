using System.Globalization;
using System.Text.RegularExpressions;
using Artefactus.Core;
using Microsoft.AspNetCore.Http;

namespace Artefactus.Server;

/// <summary>
/// The loopback content server. The Host header picks the artifact: http://&lt;id&gt;.localhost/ serves its working folder,
/// http://&lt;id&gt;-v&lt;n&gt;.localhost/ a stored version, and /_kit/&lt;style&gt;/... on any artifact host serves a style kit.
/// Anything that is not exactly an artifact host gets 421; anything unsafe or missing gets 404.
/// </summary>
internal sealed partial class ContentEndpoint
{
    const string WorkingCache = "no-store";
    const string VersionCache = "public, max-age=31536000, immutable";

    /// <summary>Kit files change with updates of the program; an hour keeps them fast without pinning an old copy for long.</summary>
    const string KitCache = "public, max-age=3600";

    readonly IArtifactStore _store;
    readonly IStyleRegistry _styles;
    readonly Func<int> _port;

    public ContentEndpoint(IArtifactStore store, IStyleRegistry styles, Func<int> port)
    {
        _store = store;
        _styles = styles;
        _port = port;
    }

    [GeneratedRegex("^[0-9a-hjkmnp-tv-z]{26}(-v[0-9]{1,9})?\\.localhost(:[0-9]{1,5})?$", RegexOptions.CultureInvariant)]
    private static partial Regex ArtifactHost();

    public async Task HandleAsync(HttpContext context, CancellationToken shutdown)
    {
        var response = context.Response;
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Referrer-Policy"] = "no-referrer";

        var method = context.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
        {
            response.Headers.Allow = "GET, HEAD";
            await HttpJson.WriteTextAsync(context, StatusCodes.Status405MethodNotAllowed, "Only GET and HEAD.");
            return;
        }

        var host = context.Request.Host.Value ?? string.Empty;
        if (!IsArtifactHost(host) || !ContentUrls.TryParseHost(host, out var id, out var version))
        {
            response.Headers.CacheControl = WorkingCache;
            await HttpJson.WriteTextAsync(context, StatusCodes.Status421MisdirectedRequest, "Not an artifact address.");
            return;
        }

        var path = context.Request.Path.Value ?? "/";
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, shutdown);
        if (path.StartsWith(ContentUrls.KitPrefix, StringComparison.Ordinal))
        {
            await ServeKitAsync(context, path[ContentUrls.KitPrefix.Length..], linked.Token);
            return;
        }

        var file = await _store.OpenContentAsync(id, version, path.TrimStart('/'), linked.Token).ConfigureAwait(false);
        if (file is null)
        {
            response.Headers.CacheControl = WorkingCache;
            await HttpJson.WriteTextAsync(context, StatusCodes.Status404NotFound, "Not found.");
            return;
        }

        await using (file.Content.ConfigureAwait(false))
        {
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = file.ContentType;
            response.ContentLength = file.Length;
            response.Headers.CacheControl = file.Immutable ? VersionCache : WorkingCache;
            if (HttpMethods.IsHead(method)) return;
            await file.Content.CopyToAsync(response.Body, linked.Token).ConfigureAwait(false);
        }
    }

    bool IsArtifactHost(string host)
    {
        var lower = host.ToLowerInvariant();
        if (!ArtifactHost().IsMatch(lower)) return false;
        var colon = lower.LastIndexOf(':');
        if (colon < 0) return true;
        return int.TryParse(lower[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port == _port();
    }

    async Task ServeKitAsync(HttpContext context, string rest, CancellationToken ct)
    {
        var slash = rest.IndexOf('/');
        var full = slash > 0 ? _styles.KitFilePath(rest[..slash], rest[(slash + 1)..]) : null;
        var response = context.Response;
        if (full is null)
        {
            response.Headers.CacheControl = WorkingCache;
            await HttpJson.WriteTextAsync(context, StatusCodes.Status404NotFound, "Not found.");
            return;
        }

        FileStream stream;
        try
        {
            stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, useAsync: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            response.Headers.CacheControl = WorkingCache;
            await HttpJson.WriteTextAsync(context, StatusCodes.Status404NotFound, "Not found.");
            return;
        }

        await using (stream.ConfigureAwait(false))
        {
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = ContentTypes.For(full);
            response.ContentLength = stream.Length;
            response.Headers.CacheControl = KitCache;
            if (HttpMethods.IsHead(context.Request.Method)) return;
            await stream.CopyToAsync(response.Body, ct).ConfigureAwait(false);
        }
    }
}
