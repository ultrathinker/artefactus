using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Artefactus.Core;

namespace Artefactus.Server;

/// <summary>Who is calling: loopback callers get file system paths; the author falls back to what the client sent.</summary>
internal sealed record CallContext(bool IsLoopback, string Remote, string DefaultAuthor);

/// <summary>The answer of one tool call: the text the model reads, the structured copy, and whether it is a refusal.</summary>
internal sealed record ToolCallResult(string Text, JsonObject? Structured, bool IsError);

/// <summary>Turns tool arguments into store calls and the results into MCP tool results.</summary>
internal sealed class McpTools
{
    const int MaxTextBytes = 200 * 1024;
    const int MaxBinaryBytes = 1024 * 1024;

    readonly IArtifactStore _store;
    readonly IStyleRegistry _styles;
    readonly Func<int> _contentPort;
    readonly Func<IArtifactPresenter?> _presenter;

    public McpTools(IArtifactStore store, IStyleRegistry styles, Func<int> contentPort, Func<IArtifactPresenter?>? presenter = null)
    {
        _store = store;
        _styles = styles;
        _contentPort = contentPort;
        _presenter = presenter ?? (() => null);
    }

    public async Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, CallContext caller, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var target = Text(arguments, "id");
        if (!McpToolCatalog.IsKnown(name))
        {
            LogCall(caller, name, target, "unknown tool", started);
            throw new McpRpcException(-32602, $"Unknown tool '{name}'. Call tools/list and use one of the listed tools.");
        }

        try
        {
            ToolArguments.CheckKnown(arguments, McpToolCatalog.Fields(name));
            var result = name switch
            {
                McpToolCatalog.GetStyleGuide => StyleGuide(arguments),
                McpToolCatalog.GetTemplate => Template(arguments),
                McpToolCatalog.CreateArtifact => await CreateAsync(arguments, caller, ct).ConfigureAwait(false),
                McpToolCatalog.PublishArtifact => await PublishAsync(arguments, caller, ct).ConfigureAwait(false),
                McpToolCatalog.EditArtifact => await EditAsync(arguments, caller, ct).ConfigureAwait(false),
                McpToolCatalog.UpdateArtifact => await UpdateAsync(arguments, caller, ct).ConfigureAwait(false),
                McpToolCatalog.GetArtifact => await GetAsync(arguments, caller, ct).ConfigureAwait(false),
                McpToolCatalog.ListArtifacts => await ListAsync(arguments, ct).ConfigureAwait(false),
                McpToolCatalog.ListFacets => await FacetsAsync(ct).ConfigureAwait(false),
                McpToolCatalog.ImportPath => await ImportAsync(arguments, caller, ct).ConfigureAwait(false),
                McpToolCatalog.ShowArtifact => await ShowAsync(arguments, ct).ConfigureAwait(false),
                _ => throw new McpRpcException(-32602, $"Unknown tool '{name}'. Call tools/list and use one of the listed tools."),
            };
            target ??= result.Structured?["id"]?.GetValue<string>();
            LogCall(caller, name, target, "ok" + VersionNote(result), started);
            return result;
        }
        catch (ArtefactusException error)
        {
            LogCall(caller, name, target, "refused " + error.Code, started);
            return Failure(error.Code, error.Message, error.Hint);
        }
        catch (OperationCanceledException)
        {
            LogCall(caller, name, target, "cancelled", started);
            throw;
        }
        catch (Exception error)
        {
            LogCall(caller, name, target, "failed " + error.GetType().Name, started);
            Log.Error($"The tool {name} failed.", error);
            return Failure("internal_error", "Artefactus could not complete the call: " + error.Message,
                "Try again; if it keeps failing, tell the owner.");
        }
    }

    // ---------------------------------------------------------------- styles

    ToolCallResult StyleGuide(JsonElement arguments)
    {
        var requested = ToolArguments.OptionalString(arguments, "style");
        var mainId = _styles.MainStyleId;
        var id = string.IsNullOrWhiteSpace(requested) ? mainId : requested.Trim();
        var text = new StringBuilder();
        if (_styles.Packs.Count == 0)
        {
            text.Append("# Artefactus rules\n\nNo style packs are installed; follow these rules.\n\n").Append(McpText.GeneralRules);
            return Success(text.ToString(), new JsonObject { ["style"] = null, ["other_styles"] = new JsonArray() });
        }

        var pack = _styles.Get(id) ?? throw new ArtefactusException(ArtefactusException.NotFound, $"There is no style '{id}'.",
            "Styles: " + string.Join(", ", _styles.Packs.Select(p => p.Id)) + ".");
        var isMain = string.Equals(pack.Id, mainId, StringComparison.OrdinalIgnoreCase);
        var kitFiles = _styles.KitFiles(pack.Id);

        text.Append("# Style: ").Append(pack.Name).Append(" (").Append(pack.Id).Append(')')
            .Append(isMain ? " - the owner's main style\n\n" : "\n\n");
        if (pack.Description.Length > 0) text.Append(pack.Description).Append("\n\n");
        var credits = new List<string>();
        if (pack.License is not null) credits.Add("License: " + pack.License);
        if (pack.Source is not null) credits.Add("Source: " + pack.Source);
        if (pack.Attribution is not null) credits.Add("Attribution: " + pack.Attribution);
        if (credits.Count > 0) text.Append(string.Join(" | ", credits)).Append("\n\n");

        text.Append("## Rules for every artifact\n\n").Append(McpText.GeneralRules).Append("\n\n");
        if (_styles.ReadGuide(pack.Id) is { } guide && guide.Trim().Length > 0)
            text.Append("## Style guide\n\n").Append(guide.Trim()).Append("\n\n");

        if (pack.Templates.Count > 0)
        {
            text.Append("## Templates (get_template with style=\"").Append(pack.Id).Append("\" and the name)\n\n");
            foreach (var template in pack.Templates) text.Append("- ").Append(template.Name).Append(": ").Append(template.Title).Append('\n');
            text.Append('\n');
        }

        if (pack.HasKit && kitFiles.Count > 0)
        {
            text.Append("## Kit files\n\nLink them as /_kit/").Append(pack.Id).Append("/<file> (root-relative; served offline by the viewer):\n\n");
            foreach (var file in kitFiles) text.Append("- /_kit/").Append(pack.Id).Append('/').Append(file).Append('\n');
            text.Append('\n');
        }

        var others = _styles.Packs.Where(p => p.Id != pack.Id).ToList();
        if (others.Count > 0)
        {
            text.Append("## Other styles (get_style_guide with style=<id>)\n\n");
            foreach (var other in others)
            {
                text.Append("- ").Append(other.Id).Append(": ").Append(other.Name);
                if (other.Description.Length > 0) text.Append(" - ").Append(other.Description);
                text.Append('\n');
            }
        }

        var structured = new JsonObject
        {
            ["style"] = pack.Id,
            ["name"] = pack.Name,
            ["main"] = isMain,
            ["license"] = pack.License,
            ["templates"] = new JsonArray(pack.Templates.Select(t => (JsonNode?)new JsonObject { ["name"] = t.Name, ["title"] = t.Title }).ToArray()),
            ["kit_url"] = pack.HasKit ? ContentUrls.KitPrefix + pack.Id + "/" : null,
            ["kit_files"] = new JsonArray(kitFiles.Select(f => (JsonNode?)f).ToArray()),
            ["other_styles"] = new JsonArray(others.Select(o => (JsonNode?)new JsonObject { ["id"] = o.Id, ["name"] = o.Name }).ToArray()),
        };
        return Success(text.ToString().TrimEnd() + "\n", structured);
    }

    ToolCallResult Template(JsonElement arguments)
    {
        var style = ToolArguments.OptionalString(arguments, "style");
        var id = string.IsNullOrWhiteSpace(style) ? _styles.MainStyleId : style.Trim();
        var name = ToolArguments.RequiredString(arguments, "name").Trim();
        var pack = _styles.Get(id) ?? throw new ArtefactusException(ArtefactusException.NotFound, $"There is no style '{id}'.",
            "Call get_style_guide to see the styles.");
        var html = _styles.ReadTemplate(pack.Id, name) ?? throw new ArtefactusException(ArtefactusException.NotFound,
            $"The style '{pack.Id}' has no template '{name}'.",
            pack.Templates.Count == 0 ? "This style has no templates." : "Templates: " + string.Join(", ", pack.Templates.Select(t => t.Name)) + ".");
        var title = pack.Templates.First(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)).Title;
        return Success(html, new JsonObject { ["style"] = pack.Id, ["name"] = name, ["title"] = title });
    }

    // ---------------------------------------------------------------- artifacts

    async Task<ToolCallResult> CreateAsync(JsonElement arguments, CallContext caller, CancellationToken ct)
    {
        var entry = ToolArguments.OptionalString(arguments, "entry");
        var files = ToolArguments.Files(arguments, NormalizedEntry(entry) ?? "index.html");
        var title = ToolArguments.RequiredString(arguments, "title");
        var (headline, description) = CardTexts(arguments);
        var request = new CreateArtifactRequest(
            title,
            description,
            ToolArguments.OptionalString(arguments, "project"),
            ToolArguments.OptionalString(arguments, "category"),
            ToolArguments.OptionalStrings(arguments, "tags"),
            Author(arguments, caller),
            ArtifactSource.Mcp,
            files,
            entry,
            ToolArguments.OptionalString(arguments, "id"),
            headline);
        var created = await _store.CreateAsync(request, ct).ConfigureAwait(false);
        var details = await _store.GetAsync(created.Id, ct).ConfigureAwait(false);
        var structured = new JsonObject
        {
            ["id"] = created.Id,
            ["state"] = created.State == ArtifactState.Published ? "published" : "draft",
            ["version"] = created.Version,
            ["url"] = Url(created.Id, details?.Summary.Entry),
        };
        if (caller.IsLoopback) structured["path"] = created.WorkingPath;
        structured["warnings"] = Warnings(created.Warnings);

        string next;
        if (created.State == ArtifactState.Published)
            next = created.Warnings.Count == 0
                ? $"Published as v{created.Version}; the owner sees it in the Artefactus window."
                : $"Published as v{created.Version}. Fix the warnings with update_artifact if they matter.";
        else if (caller.IsLoopback)
            next = $"Draft created. Write {details?.Summary.Entry ?? "index.html"} (and its assets) into path, then call publish_artifact with this id.";
        else
            next = "Draft created. You are not on the owner's machine: send the page with update_artifact (html or files) to publish it.";
        structured["next"] = next;
        return Success(structured);
    }

    async Task<ToolCallResult> PublishAsync(JsonElement arguments, CallContext caller, CancellationToken ct)
    {
        var id = ToolArguments.RequiredString(arguments, "id");
        var result = await _store.PublishAsync(id, ToolArguments.OptionalString(arguments, "note"), Author(arguments, caller), ct)
            .ConfigureAwait(false);
        return Success(await PublishedAsync(result, ct).ConfigureAwait(false));
    }

    async Task<ToolCallResult> EditAsync(JsonElement arguments, CallContext caller, CancellationToken ct)
    {
        var id = ToolArguments.RequiredString(arguments, "id");
        if (!caller.IsLoopback)
        {
            var remote = await _store.GetAsync(id, ct).ConfigureAwait(false) ?? throw Missing(id);
            if (remote.Summary.DeletedAt is not null) throw InTrash(id);
            return Success(new JsonObject
            {
                ["id"] = remote.Summary.Id,
                ["version"] = remote.Summary.CurrentVersion,
                ["url"] = Url(remote.Summary.Id, remote.Summary.Entry),
                ["next"] = "You are not on the owner's machine, so there is no folder to edit. Read files with get_artifact (path) and " +
                    "send changes with update_artifact (html or files).",
            });
        }

        var path = await _store.OpenForEditAsync(id, ct).ConfigureAwait(false);
        var details = await _store.GetAsync(id, ct).ConfigureAwait(false) ?? throw Missing(id);
        return Success(new JsonObject
        {
            ["id"] = details.Summary.Id,
            ["version"] = details.Summary.CurrentVersion,
            ["path"] = path,
            ["entry"] = details.Summary.Entry,
            ["url"] = Url(details.Summary.Id, details.Summary.Entry),
            ["next"] = "Edit the files in path, then call publish_artifact with a short note.",
        });
    }

    async Task<ToolCallResult> UpdateAsync(JsonElement arguments, CallContext caller, CancellationToken ct)
    {
        var id = ToolArguments.RequiredString(arguments, "id");
        var entry = ToolArguments.OptionalString(arguments, "entry");
        var htmlTarget = NormalizedEntry(entry);
        if (htmlTarget is null && ToolArguments.OptionalString(arguments, "html") is not null)
        {
            var current = await _store.GetAsync(id, ct).ConfigureAwait(false) ?? throw Missing(id);
            htmlTarget = current.Summary.Entry;
        }

        var files = ToolArguments.Files(arguments, htmlTarget ?? "index.html");
        // The texts of the card can be changed, not taken away: every artifact an agent touches keeps both.
        var headline = ToolArguments.OptionalString(arguments, "headline") is { } word ? CardCopy.Headline(word) : null;
        var description = ToolArguments.OptionalString(arguments, "description") is { } text ? CardCopy.Description(text) : null;
        var before = await _store.GetAsync(id, ct).ConfigureAwait(false);
        var result = await _store.UpdateAsync(new UpdateArtifactRequest(
            id,
            ToolArguments.OptionalString(arguments, "title"),
            description,
            ToolArguments.OptionalString(arguments, "project"),
            ToolArguments.OptionalString(arguments, "category"),
            ToolArguments.OptionalStrings(arguments, "tags"),
            files,
            ToolArguments.OptionalBool(arguments, "replace_all") ?? false,
            ToolArguments.OptionalString(arguments, "note"),
            Author(arguments, caller),
            entry,
            headline), ct).ConfigureAwait(false);
        var structured = await PublishedAsync(result, ct).ConfigureAwait(false);
        structured["published"] = before is not null && result.Version != before.Summary.CurrentVersion;
        return Success(structured);
    }

    async Task<JsonObject> PublishedAsync(PublishResult result, CancellationToken ct)
    {
        var details = await _store.GetAsync(result.Id, ct).ConfigureAwait(false);
        return new JsonObject
        {
            ["id"] = result.Id,
            ["version"] = result.Version,
            ["url"] = Url(result.Id, details?.Summary.Entry),
            ["warnings"] = Warnings(result.Warnings),
        };
    }

    async Task<ToolCallResult> GetAsync(JsonElement arguments, CallContext caller, CancellationToken ct)
    {
        var id = ToolArguments.RequiredString(arguments, "id");
        var version = ToolArguments.OptionalInt(arguments, "version", 1, int.MaxValue);
        var path = ToolArguments.OptionalString(arguments, "path");
        var includeEntry = ToolArguments.OptionalBool(arguments, "include_entry") ?? false;
        var details = await _store.GetAsync(id, ct).ConfigureAwait(false) ?? throw Missing(id);
        var summary = details.Summary;
        if (version is { } wanted && details.Versions.All(v => v.Version != wanted || !v.FileAvailable))
            throw new ArtefactusException(ArtefactusException.NotFound, $"Version {wanted} of '{summary.Id}' is not stored.",
                "Available versions: " + string.Join(", ", details.Versions.Where(v => v.FileAvailable).Select(v => v.Version)) + ".");

        var structured = new JsonObject
        {
            ["id"] = summary.Id,
            ["title"] = summary.Title,
            ["headline"] = summary.Headline,
            ["description"] = summary.Description,
            ["project"] = summary.Project,
            ["category"] = summary.CategoryName,
            ["tags"] = new JsonArray(summary.Tags.Select(t => (JsonNode?)t).ToArray()),
            ["author"] = summary.Author,
            ["source"] = summary.Source.ToString().ToLowerInvariant(),
            ["state"] = summary.State == ArtifactState.Published ? "published" : "draft",
            ["entry"] = summary.Entry,
            ["version"] = summary.CurrentVersion,
            ["created_at"] = Iso(summary.CreatedAt),
            ["updated_at"] = Iso(summary.UpdatedAt),
            ["published_at"] = summary.PublishedAt is { } published ? Iso(published) : null,
            ["size_bytes"] = summary.SizeBytes,
            ["archived"] = !summary.Hot,
            ["in_trash"] = summary.DeletedAt is not null,
            ["url"] = Url(summary.Id, summary.Entry),
        };
        if (caller.IsLoopback) structured["path"] = details.WorkingPath;
        structured["versions"] = new JsonArray(details.Versions.Select(v => (JsonNode?)new JsonObject
        {
            ["version"] = v.Version,
            ["created_at"] = Iso(v.CreatedAt),
            ["note"] = v.Note,
            ["author"] = v.Author,
            ["size_bytes"] = v.FileAvailable ? v.SizeBytes : null,
            ["available"] = v.FileAvailable,
        }).ToArray());

        var files = await _store.ListFilesAsync(summary.Id, version, ct).ConfigureAwait(false) ?? [];
        structured["files"] = new JsonArray(files.Take(500).Select(f => (JsonNode?)new JsonObject { ["path"] = f.Path, ["size"] = f.Size }).ToArray());
        if (files.Count > 500) structured["files_truncated"] = true;

        if (includeEntry)
        {
            var entry = version is { } v ? details.Versions.First(x => x.Version == v).Entry : summary.Entry;
            structured["entry_text"] = await ReadTextAsync(summary.Id, version, entry, ct).ConfigureAwait(false) is { } text
                ? text.Text
                : null;
        }

        if (path is not null) structured["file"] = await ReadFileAsync(summary.Id, version, path, ct).ConfigureAwait(false);
        return Success(structured);
    }

    async Task<(string Text, bool Truncated)?> ReadTextAsync(string id, int? version, string path, CancellationToken ct)
    {
        var file = await _store.ReadFileAsync(id, version, path, ct).ConfigureAwait(false);
        if (file is null) return null;
        using (file.Content)
        {
            var (bytes, truncated) = await ReadUpToAsync(file.Content, MaxTextBytes, ct).ConfigureAwait(false);
            return (DecodeUtf8(bytes, truncated), truncated);
        }
    }

    async Task<JsonObject> ReadFileAsync(string id, int? version, string path, CancellationToken ct)
    {
        var file = await _store.ReadFileAsync(id, version, path, ct).ConfigureAwait(false)
            ?? throw new ArtefactusException(ArtefactusException.NotFound, $"The artifact has no file '{path}'.",
                "The files list of get_artifact shows the paths.");
        using (file.Content)
        {
            var isText = ContentTypes.IsText(path);
            var limit = isText ? MaxTextBytes : MaxBinaryBytes;
            if (!isText && file.Length > MaxBinaryBytes)
                throw new ArtefactusException(ArtefactusException.TooLarge, $"'{path}' is {file.Length} bytes; binary files are returned up to 1 MB.",
                    "Read a smaller file.");
            var (bytes, truncated) = await ReadUpToAsync(file.Content, limit, ct).ConfigureAwait(false);
            var result = new JsonObject { ["path"] = path, ["size"] = file.Length, ["content_type"] = file.ContentType };
            if (isText)
            {
                result["text"] = DecodeUtf8(bytes, truncated);
                result["truncated"] = truncated;
            }
            else
            {
                result["base64"] = Convert.ToBase64String(bytes);
            }

            return result;
        }
    }

    static async Task<(byte[] Bytes, bool Truncated)> ReadUpToAsync(Stream stream, int limit, CancellationToken ct)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, limit + 1 - buffer.Length)), ct).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > limit) return (buffer.ToArray()[..limit], true);
        }

        return (buffer.ToArray(), false);
    }

    /// <summary>UTF-8 text; a cut in the middle of a character at the end of a truncated read is dropped.</summary>
    static string DecodeUtf8(byte[] bytes, bool truncated)
    {
        var text = Encoding.UTF8.GetString(bytes);
        return truncated && text.EndsWith('�') ? text.TrimEnd('�') : text;
    }

    async Task<ToolCallResult> ListAsync(JsonElement arguments, CancellationToken ct)
    {
        string? categoryId = null;
        var category = ToolArguments.OptionalString(arguments, "category");
        if (!string.IsNullOrWhiteSpace(category))
        {
            var categories = await _store.GetCategoriesAsync(ct).ConfigureAwait(false);
            categoryId = categories.FirstOrDefault(c => string.Equals(c.Name, category.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;
            if (categoryId is null)
                return Success(new JsonObject
                {
                    ["items"] = new JsonArray(),
                    ["next_cursor"] = null,
                    ["note"] = $"There is no category '{category.Trim()}'; list_facets shows the categories.",
                });
        }

        var page = await _store.ListAsync(new ArtifactQuery(
            ToolArguments.OptionalString(arguments, "project"),
            categoryId,
            ToolArguments.OptionalString(arguments, "tag"),
            ToolArguments.OptionalString(arguments, "query"),
            Limit: ToolArguments.OptionalInt(arguments, "limit", 1, 100) ?? 20,
            Cursor: ToolArguments.OptionalString(arguments, "cursor")), ct).ConfigureAwait(false);
        return Success(new JsonObject
        {
            ["items"] = new JsonArray(page.Items.Select(i => (JsonNode?)new JsonObject
            {
                ["id"] = i.Id,
                ["title"] = i.Title,
                ["headline"] = i.Headline,
                ["description"] = i.Description,
                ["project"] = i.Project,
                ["category"] = i.CategoryName,
                ["tags"] = new JsonArray(i.Tags.Select(t => (JsonNode?)t).ToArray()),
                ["author"] = i.Author,
                ["state"] = i.State == ArtifactState.Published ? "published" : "draft",
                ["version"] = i.CurrentVersion,
                ["published_at"] = i.PublishedAt is { } published ? Iso(published) : null,
                ["updated_at"] = Iso(i.UpdatedAt),
                ["url"] = Url(i.Id, i.Entry),
            }).ToArray()),
            ["next_cursor"] = page.NextCursor,
        });
    }

    async Task<ToolCallResult> FacetsAsync(CancellationToken ct)
    {
        var facets = await _store.GetFacetsAsync(ct).ConfigureAwait(false);
        return Success(new JsonObject
        {
            ["projects"] = Counts(facets.Projects.Select(p => (p.Value, p.Count))),
            ["categories"] = Counts(facets.Categories.Select(c => (c.Name, c.Count))),
            ["tags"] = Counts(facets.Tags.Select(t => (t.Value, t.Count))),
        });
    }

    static JsonArray Counts(IEnumerable<(string Name, int Count)> values) =>
        new(values.Select(v => (JsonNode?)new JsonObject { ["name"] = v.Name, ["count"] = v.Count }).ToArray());

    async Task<ToolCallResult> ImportAsync(JsonElement arguments, CallContext caller, CancellationToken ct)
    {
        if (!caller.IsLoopback)
            throw new ArtefactusException(ArtefactusException.InvalidArgument,
                "import_path reads files of the owner's machine and works only for agents running on it.",
                "Send the page with create_artifact (html or files) instead.");
        var path = ToolArguments.RequiredString(arguments, "path");
        var (headline, description) = CardTexts(arguments);
        var result = await _store.ImportAsync(path, new CreateArtifactRequest(
            ToolArguments.OptionalString(arguments, "title") ?? string.Empty,
            description,
            ToolArguments.OptionalString(arguments, "project"),
            ToolArguments.OptionalString(arguments, "category"),
            ToolArguments.OptionalStrings(arguments, "tags"),
            Author(arguments, caller),
            ArtifactSource.Import,
            Entry: ToolArguments.OptionalString(arguments, "entry"),
            Headline: headline), ct).ConfigureAwait(false);
        return Success(await PublishedAsync(result, ct).ConfigureAwait(false));
    }

    async Task<ToolCallResult> ShowAsync(JsonElement arguments, CancellationToken ct)
    {
        var id = ToolArguments.RequiredString(arguments, "id");
        var request = new ShowArtifactRequest(id, ToolArguments.OptionalString(arguments, "selector"),
            ToolArguments.OptionalString(arguments, "text"), ToolArguments.OptionalInt(arguments, "y", 0, 10_000_000));
        var details = await _store.GetAsync(id, ct).ConfigureAwait(false) ?? throw Missing(id);
        if (details.Summary.DeletedAt is not null) throw InTrash(id);
        if (_presenter() is not { } presenter)
            throw new ArtefactusException(ArtefactusException.InvalidArgument,
                "There is no Artefactus window here to show the artifact in.", "Give the owner the artifact id or its url instead.");

        // The window waits for the page to load (up to about ten seconds); a little more is allowed for the round trip.
        var result = await presenter.ShowAsync(request, ct).WaitAsync(TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        var structured = new JsonObject
        {
            ["id"] = id,
            ["shown"] = result.Shown,
            ["place_found"] = result.PlaceFound,
            ["message"] = result.Message,
        };
        return Success(result.Message, structured);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>
    /// The two texts of the card, which the author of a new artifact has to give: the big word and the short text, each
    /// within what a card shows (<see cref="CardCopy"/>). A refusal says what is wrong and how to write it.
    /// </summary>
    static (string Headline, string Description) CardTexts(JsonElement arguments) =>
        (CardCopy.Headline(ToolArguments.RequiredString(arguments, "headline", CardCopy.HeadlineHint)),
            CardCopy.Description(ToolArguments.RequiredString(arguments, "description", CardCopy.DescriptionHint)));

    string Url(string id, string? entry) => ContentUrls.For(id, null, entry ?? "index.html", _contentPort());

    static string? NormalizedEntry(string? entry) =>
        entry is not null && PathRules.TryNormalize(entry, out var normalized, out _) ? normalized : null;

    static string Author(JsonElement arguments, CallContext caller)
    {
        var given = ToolArguments.OptionalString(arguments, "author");
        return string.IsNullOrWhiteSpace(given) ? caller.DefaultAuthor : given.Trim();
    }

    static JsonArray Warnings(IReadOnlyList<string> warnings) => new(warnings.Select(w => (JsonNode?)w).ToArray());

    static string Iso(DateTimeOffset value) => value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    static ArtefactusException Missing(string id) =>
        new(ArtefactusException.NotFound, $"There is no artifact '{id}'.", "Check the id; list_artifacts shows the existing ones.");

    static ArtefactusException InTrash(string id) =>
        new(ArtefactusException.InTrash, $"The artifact '{id}' is in the owner's trash.", "Create a new artifact instead.");

    static ToolCallResult Success(JsonObject structured) => new(structured.ToJsonString(HttpJson.Options), structured, false);

    static ToolCallResult Success(string text, JsonObject structured) => new(text, structured, false);

    static ToolCallResult Failure(string code, string message, string? hint)
    {
        var structured = new JsonObject { ["error"] = code, ["message"] = message, ["hint"] = hint };
        return new ToolCallResult(hint is null ? message : message + " Fix: " + hint, structured, true);
    }

    static string? Text(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    static string VersionNote(ToolCallResult result) =>
        result.Structured?["version"] is JsonValue version ? " v" + version.ToJsonString() : string.Empty;

    static void LogCall(CallContext caller, string tool, string? id, string outcome, long started)
    {
        var took = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var shortId = id is { Length: > 26 } ? id[..26] : id;
        Log.Call($"{caller.Remote} {tool}{(shortId is null ? string.Empty : " id=" + shortId)} -> {outcome} {took.ToString(CultureInfo.InvariantCulture)}ms");
    }
}
