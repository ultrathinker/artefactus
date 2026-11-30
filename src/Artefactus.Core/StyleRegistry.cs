using System.Text.Json;
using System.Text.RegularExpressions;

namespace Artefactus.Core;

/// <summary>
/// Reads the style packs under <c>stylesRoot</c> (one folder per pack with pack.json) and keeps the main style in the settings.
/// A pack.json looks like {"id","name","description","source","license","attribution","templates":[{"name","title","file"}]};
/// template files live under templates/, shared CSS/JS under kit/ (served as /_kit/&lt;id&gt;/...). A broken pack is skipped
/// with a log line; a pack without a templates list gets templates/*.html.
/// </summary>
public sealed class StyleRegistry : IStyleRegistry
{
    /// <summary>The style that is main when the settings name none that exists.</summary>
    public const string DefaultStyleId = "artefactus";

    static readonly Regex SafeId = new("^[a-z0-9][a-z0-9_-]{0,63}$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    readonly string _root;
    readonly ISettingsStore _settings;
    readonly IReadOnlyList<StylePack> _packs;
    readonly Dictionary<string, string> _folders = new(StringComparer.OrdinalIgnoreCase);

    public StyleRegistry(string stylesRoot, ISettingsStore settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stylesRoot);
        ArgumentNullException.ThrowIfNull(settings);
        _root = Path.GetFullPath(stylesRoot);
        _settings = settings;
        _packs = Scan();
    }

    /// <summary>The packs: the default style first, then by id.</summary>
    public IReadOnlyList<StylePack> Packs => _packs;

    public string MainStyleId
    {
        get
        {
            var wanted = _settings.Current.MainStyle;
            if (Get(wanted) is { } main) return main.Id;
            if (Get(DefaultStyleId) is { } fallback) return fallback.Id;
            return _packs.Count > 0 ? _packs[0].Id : string.Empty;
        }
    }

    public StylePack? Get(string id) =>
        string.IsNullOrWhiteSpace(id) ? null : _packs.FirstOrDefault(p => string.Equals(p.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));

    public void SetMainStyle(string id)
    {
        var pack = Get(id) ?? throw new ArgumentException($"There is no style pack '{id}'.", nameof(id));
        _settings.Update(settings => settings with { MainStyle = pack.Id });
    }

    public string? ReadGuide(string id)
    {
        if (Get(id) is not { } pack) return null;
        var path = Path.Combine(_folders[pack.Id], "GUIDE.md");
        return ReadText(path);
    }

    public string? ReadTemplate(string id, string name) => TemplatePath(id, name) is { } path ? ReadText(path) : null;

    public string? TemplatePath(string id, string name)
    {
        if (Get(id) is not { } pack || string.IsNullOrWhiteSpace(name)) return null;
        var template = pack.Templates.FirstOrDefault(t => string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (template is null) return null;
        var templates = Path.Combine(_folders[pack.Id], "templates");
        return SafeFile(templates, template.FileName);
    }

    public string? KitFilePath(string id, string relativePath)
    {
        if (Get(id) is not { HasKit: true } pack) return null;
        return SafeFile(Path.Combine(_folders[pack.Id], "kit"), relativePath);
    }

    public IReadOnlyList<string> KitFiles(string id)
    {
        if (Get(id) is not { HasKit: true } pack) return [];
        var kit = Path.Combine(_folders[pack.Id], "kit");
        var result = new List<string>();
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(kit));
        while (pending.Count > 0 && result.Count < 500)
        {
            foreach (var entry in pending.Pop().EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (entry is DirectoryInfo sub) pending.Push(sub);
                else if (PathRules.TryNormalize(Path.GetRelativePath(kit, entry.FullName), out var relative, out _)) result.Add(relative);
            }
        }

        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    /// <summary>The full path of an existing file under <paramref name="folder"/>, or null for anything unsafe or missing.</summary>
    static string? SafeFile(string folder, string relativePath)
    {
        if (!PathRules.TryNormalize(relativePath, out var relative, out _)) return null;
        var full = PathRules.Resolve(folder, relative);
        if (full is null || !File.Exists(full) || PathRules.CrossesReparsePoint(folder, full)) return null;
        return full;
    }

    static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not read {path}: {error.Message}");
            return null;
        }
    }

    List<StylePack> Scan()
    {
        var packs = new List<StylePack>();
        if (!Directory.Exists(_root))
        {
            Log.Warn($"The styles folder {_root} does not exist; no style packs are available.");
            return packs;
        }

        foreach (var folder in Directory.EnumerateDirectories(_root).Order(StringComparer.OrdinalIgnoreCase))
        {
            var folderName = Path.GetFileName(folder);
            try
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
                var manifest = Path.Combine(folder, "pack.json");
                if (!File.Exists(manifest)) continue;
                var pack = ReadPack(folder, folderName, manifest);
                if (pack is null) continue;
                if (_folders.ContainsKey(pack.Id))
                {
                    Log.Warn($"The style pack {folderName} repeats the id {pack.Id}; skipped.");
                    continue;
                }

                _folders[pack.Id] = folder;
                packs.Add(pack);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                Log.Warn($"The style pack {folderName} is broken and was skipped: {error.Message}");
            }
        }

        return packs
            .OrderBy(p => string.Equals(p.Id, DefaultStyleId, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    static StylePack? ReadPack(string folder, string folderName, string manifestPath)
    {
        var data = JsonSerializer.Deserialize<PackJson>(File.ReadAllText(manifestPath), JsonOptions);
        if (data is null)
        {
            Log.Warn($"The style pack {folderName} has an empty pack.json; skipped.");
            return null;
        }

        if (!SafeId.IsMatch(folderName))
        {
            Log.Warn($"The style pack folder name '{folderName}' is not a valid id (letters, digits, - and _); skipped.");
            return null;
        }

        var id = folderName;
        if (!string.IsNullOrWhiteSpace(data.Id) && !string.Equals(data.Id.Trim(), folderName, StringComparison.OrdinalIgnoreCase))
            Log.Warn($"The style pack {folderName} declares the id '{data.Id}'; the folder name is used.");

        var templatesFolder = Path.Combine(folder, "templates");
        var templates = new List<StyleTemplate>();
        if (data.Templates is { Count: > 0 })
        {
            foreach (var template in data.Templates)
            {
                if (template is null || string.IsNullOrWhiteSpace(template.Name) || string.IsNullOrWhiteSpace(template.File))
                {
                    Log.Warn($"The style pack {id} has a template without a name or a file; skipped it.");
                    continue;
                }

                var file = template.File.Trim().Replace('\\', '/');
                if (file.StartsWith("templates/", StringComparison.OrdinalIgnoreCase)) file = file["templates/".Length..];
                if (SafeFile(templatesFolder, file) is null)
                {
                    Log.Warn($"The template {template.Name} of the style pack {id} points to a missing or unsafe file; skipped it.");
                    continue;
                }

                if (templates.Any(t => string.Equals(t.Name, template.Name.Trim(), StringComparison.OrdinalIgnoreCase))) continue;
                templates.Add(new StyleTemplate(template.Name.Trim(), string.IsNullOrWhiteSpace(template.Title) ? template.Name.Trim() : template.Title.Trim(), file));
            }
        }
        else if (Directory.Exists(templatesFolder))
        {
            foreach (var file in Directory.EnumerateFiles(templatesFolder, "*.htm*").Order(StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                templates.Add(new StyleTemplate(name, name, Path.GetFileName(file)));
            }
        }

        return new StylePack(
            id,
            string.IsNullOrWhiteSpace(data.Name) ? id : data.Name.Trim(),
            data.Description?.Trim() ?? string.Empty,
            NullIfBlank(data.Source),
            NullIfBlank(data.License),
            NullIfBlank(data.Attribution),
            templates,
            Directory.Exists(Path.Combine(folder, "kit")));
    }

    static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    sealed class PackJson
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public string? Source { get; set; }
        public string? License { get; set; }
        public string? Attribution { get; set; }
        public List<TemplateJson?>? Templates { get; set; }
    }

    sealed class TemplateJson
    {
        public string? Name { get; set; }
        public string? Title { get; set; }
        public string? File { get; set; }
    }
}
