using System.Text.Json.Nodes;
using Artefactus.Core;

namespace Artefactus.Server;

/// <summary>The tool list served to MCP clients: names, descriptions, input schemas and annotations.</summary>
internal static class McpToolCatalog
{
    public const string GetStyleGuide = "get_style_guide";
    public const string GetTemplate = "get_template";
    public const string CreateArtifact = "create_artifact";
    public const string PublishArtifact = "publish_artifact";
    public const string EditArtifact = "edit_artifact";
    public const string UpdateArtifact = "update_artifact";
    public const string GetArtifact = "get_artifact";
    public const string ListArtifacts = "list_artifacts";
    public const string ListFacets = "list_facets";
    public const string ImportPath = "import_path";
    public const string ShowArtifact = "show_artifact";

    const string UlidPattern = "^[0-9A-HJKMNP-TV-Za-hjkmnp-tv-z]{26}$";

    public static JsonArray Tools() => new(
        Tool(GetStyleGuide, McpText.GetStyleGuideDescription, [], readOnly: true, idempotent: true,
            Str("style", McpText.StyleField, maxLength: 64)),
        Tool(GetTemplate, McpText.GetTemplateDescription, ["name"], readOnly: true, idempotent: true,
            Str("style", McpText.StyleField, maxLength: 64),
            Str("name", McpText.TemplateNameField, maxLength: 64)),
        Tool(CreateArtifact, McpText.CreateArtifactDescription, ["title", "headline", "description"], readOnly: false, idempotent: false,
            Str("title", McpText.TitleField, minLength: 1, maxLength: StoreLimits.MaxTitle),
            Headline(),
            Description(),
            Str("project", McpText.ProjectField, maxLength: StoreLimits.MaxProject),
            Str("category", McpText.CategoryField, maxLength: StoreLimits.MaxCategory),
            Tags(),
            Str("author", McpText.AuthorField, maxLength: StoreLimits.MaxAuthor),
            Str("html", McpText.HtmlField),
            Files(),
            Str("entry", McpText.EntryField, maxLength: StoreLimits.MaxFullPath),
            Str("id", McpText.ClientIdField, pattern: UlidPattern)),
        Tool(PublishArtifact, McpText.PublishArtifactDescription, ["id"], readOnly: false, idempotent: true,
            Id(),
            Str("note", McpText.NoteField, maxLength: StoreLimits.MaxNote),
            Str("author", McpText.AuthorField, maxLength: StoreLimits.MaxAuthor)),
        Tool(EditArtifact, McpText.EditArtifactDescription, ["id"], readOnly: false, idempotent: true,
            Id()),
        Tool(UpdateArtifact, McpText.UpdateArtifactDescription, ["id"], readOnly: false, idempotent: false,
            Id(),
            Str("title", McpText.TitleField, minLength: 1, maxLength: StoreLimits.MaxTitle),
            Headline(),
            Description(),
            Str("project", McpText.ProjectField, maxLength: StoreLimits.MaxProject),
            Str("category", McpText.CategoryField, maxLength: StoreLimits.MaxCategory),
            Tags(),
            Str("html", McpText.HtmlField),
            Files(),
            Bool("replace_all", McpText.ReplaceAllField),
            Str("entry", McpText.EntryField, maxLength: StoreLimits.MaxFullPath),
            Str("note", McpText.NoteField, maxLength: StoreLimits.MaxNote),
            Str("author", McpText.AuthorField, maxLength: StoreLimits.MaxAuthor)),
        Tool(GetArtifact, McpText.GetArtifactDescription, ["id"], readOnly: true, idempotent: true,
            Id(),
            Bool("include_entry", McpText.IncludeEntryField),
            Str("path", McpText.PathField, maxLength: StoreLimits.MaxFullPath),
            Int("version", McpText.VersionField, 1, int.MaxValue)),
        Tool(ListArtifacts, McpText.ListArtifactsDescription, [], readOnly: true, idempotent: true,
            Str("project", McpText.ProjectField, maxLength: StoreLimits.MaxProject),
            Str("category", McpText.CategoryField, maxLength: StoreLimits.MaxCategory),
            Str("tag", "One tag.", maxLength: StoreLimits.MaxTagLength),
            Str("query", McpText.QueryField, maxLength: 200),
            Int("limit", McpText.LimitField, 1, 100),
            Str("cursor", McpText.CursorField, maxLength: 512)),
        Tool(ListFacets, McpText.ListFacetsDescription, [], readOnly: true, idempotent: true),
        Tool(ImportPath, McpText.ImportPathDescription, ["path", "headline", "description"], readOnly: false, idempotent: false,
            Str("path", McpText.ImportPathField, minLength: 1, maxLength: 1024),
            Str("title", McpText.TitleField, maxLength: StoreLimits.MaxTitle),
            Headline(),
            Description(),
            Str("project", McpText.ProjectField, maxLength: StoreLimits.MaxProject),
            Str("category", McpText.CategoryField, maxLength: StoreLimits.MaxCategory),
            Tags(),
            Str("author", McpText.AuthorField, maxLength: StoreLimits.MaxAuthor),
            Str("entry", McpText.EntryField, maxLength: StoreLimits.MaxFullPath)),
        Tool(ShowArtifact, McpText.ShowArtifactDescription, ["id"], readOnly: true, idempotent: true,
            Id(),
            Str("selector", McpText.SelectorField, maxLength: 300),
            Str("text", McpText.FindTextField, maxLength: 300),
            Int("y", McpText.ScrollYField, 0, 10_000_000)));

    static readonly Dictionary<string, string[]> FieldMap = Tools().OfType<JsonObject>().ToDictionary(
        t => t["name"]!.GetValue<string>(),
        t => t["inputSchema"]!["properties"]!.AsObject().Select(p => p.Key).ToArray(),
        StringComparer.Ordinal);

    public static bool IsKnown(string tool) => FieldMap.ContainsKey(tool);

    /// <summary>The argument names of a tool, for the strict reader.</summary>
    public static string[] Fields(string tool) => FieldMap.TryGetValue(tool, out var fields) ? fields : [];

    static JsonObject Tool(string name, string description, string[] required, bool readOnly, bool idempotent,
        params (string Name, JsonObject Schema)[] properties)
    {
        var bag = new JsonObject();
        foreach (var (propertyName, schema) in properties) bag[propertyName] = schema;
        var input = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = bag,
            ["additionalProperties"] = false,
        };
        if (required.Length > 0) input["required"] = new JsonArray(required.Select(r => (JsonNode?)r).ToArray());

        return new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["inputSchema"] = input,
            ["annotations"] = new JsonObject
            {
                ["readOnlyHint"] = readOnly,
                ["destructiveHint"] = false,
                ["idempotentHint"] = idempotent,
                ["openWorldHint"] = false,
            },
        };
    }

    static (string, JsonObject) Id() => Str("id", McpText.IdField, pattern: UlidPattern);

    static (string, JsonObject) Headline() =>
        Str("headline", McpText.HeadlineField, minLength: CardCopy.MinHeadline, maxLength: CardCopy.MaxHeadline);

    static (string, JsonObject) Description() =>
        Str("description", McpText.DescriptionField, minLength: CardCopy.MinDescription, maxLength: CardCopy.MaxDescription);

    static (string, JsonObject) Str(string name, string description, int? minLength = null, int? maxLength = null, string? pattern = null)
    {
        var schema = new JsonObject { ["type"] = "string", ["description"] = description };
        if (minLength is { } min) schema["minLength"] = min;
        if (maxLength is { } max) schema["maxLength"] = max;
        if (pattern is not null) schema["pattern"] = pattern;
        return (name, schema);
    }

    static (string, JsonObject) Bool(string name, string description) =>
        (name, new JsonObject { ["type"] = "boolean", ["description"] = description });

    static (string, JsonObject) Int(string name, string description, int min, int max) =>
        (name, new JsonObject { ["type"] = "integer", ["description"] = description, ["minimum"] = min, ["maximum"] = max });

    static (string, JsonObject) Tags() => ("tags", new JsonObject
    {
        ["type"] = "array",
        ["description"] = McpText.TagsField,
        ["maxItems"] = StoreLimits.MaxTags,
        ["items"] = new JsonObject { ["type"] = "string", ["maxLength"] = StoreLimits.MaxTagLength },
    });

    static (string, JsonObject) Files() => ("files", new JsonObject
    {
        ["type"] = "array",
        ["description"] = McpText.FilesField,
        ["maxItems"] = StoreLimits.MaxFiles,
        ["items"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["path"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = StoreLimits.MaxFullPath },
                ["text"] = new JsonObject { ["type"] = "string", ["description"] = "UTF-8 content." },
                ["base64"] = new JsonObject { ["type"] = "string", ["description"] = "Binary content, base64." },
            },
            ["required"] = new JsonArray("path"),
            ["additionalProperties"] = false,
        },
    });
}
