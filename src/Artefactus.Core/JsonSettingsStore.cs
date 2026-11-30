using System.Text;
using System.Text.Json;

namespace Artefactus.Core;

/// <summary>settings.json in the data folder; written atomically (temp file + replace); a broken file falls back to defaults.</summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    readonly string _path;
    readonly object _gate = new();
    ArtefactusSettings _current;

    public JsonSettingsStore(ArtefactusPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = paths.Settings;
        _current = Load();
    }

    public ArtefactusSettings Current
    {
        get
        {
            lock (_gate) return _current;
        }
    }

    public event EventHandler<ArtefactusSettings>? Changed;

    /// <summary>
    /// Applies <paramref name="change"/> to the current settings, normalizes the result, saves it and raises
    /// <see cref="Changed"/>. A failed save is logged; the new settings still apply for this session.
    /// </summary>
    public void Update(Func<ArtefactusSettings, ArtefactusSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArtefactusSettings updated;
        lock (_gate)
        {
            updated = Normalize(change(_current) ?? throw new InvalidOperationException("The settings change returned null."));
            try
            {
                WriteAtomic(updated);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error($"The settings could not be saved to {_path}.", error);
            }

            _current = updated;
        }

        Changed?.Invoke(this, updated);
    }

    ArtefactusSettings Load()
    {
        if (!File.Exists(_path)) return new ArtefactusSettings();
        try
        {
            var settings = JsonSerializer.Deserialize<ArtefactusSettings>(File.ReadAllText(_path), JsonOptions);
            if (settings is null)
            {
                Log.Warn($"The settings file {_path} is empty; using the defaults.");
                return new ArtefactusSettings();
            }

            return Normalize(settings);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Log.Warn($"The settings file {_path} could not be read; using the defaults: {error.Message}");
            return new ArtefactusSettings();
        }
    }

    void WriteAtomic(ArtefactusSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The next save replaces it.
            }
        }
    }

    /// <summary>Values out of range fall back to the defaults, so a hand-edited file cannot break the program.</summary>
    internal static ArtefactusSettings Normalize(ArtefactusSettings settings)
    {
        var defaults = new ArtefactusSettings();
        var mcpPort = settings.McpPort is > 0 and <= 65535 ? settings.McpPort : defaults.McpPort;
        var contentPort = settings.ContentPort is > 0 and <= 65535 ? settings.ContentPort : defaults.ContentPort;
        if (contentPort == mcpPort) contentPort = mcpPort == defaults.ContentPort ? defaults.McpPort : defaults.ContentPort;
        return settings with
        {
            McpPort = mcpPort,
            ContentPort = contentPort,
            ArchiveAfterDays = settings.ArchiveAfterDays is >= 1 and <= 3650 ? settings.ArchiveAfterDays : defaults.ArchiveAfterDays,
            KeepVersions = settings.KeepVersions is >= 1 and <= 10000 ? settings.KeepVersions : defaults.KeepVersions,
            KeepVersionDays = settings.KeepVersionDays is >= 1 and <= 36500 ? settings.KeepVersionDays : defaults.KeepVersionDays,
            TrashDays = settings.TrashDays is >= 1 and <= 36500 ? settings.TrashDays : defaults.TrashDays,
            MainStyle = string.IsNullOrWhiteSpace(settings.MainStyle) ? defaults.MainStyle : settings.MainStyle.Trim(),
            LeftPaneWidth = double.IsFinite(settings.LeftPaneWidth) && settings.LeftPaneWidth is >= 120 and <= 4000
                ? settings.LeftPaneWidth
                : defaults.LeftPaneWidth,
        };
    }
}
