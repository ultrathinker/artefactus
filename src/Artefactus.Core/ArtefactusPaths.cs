namespace Artefactus.Core;

/// <summary>
/// Every path the application writes to lives under one data root (%LOCALAPPDATA%\Artefactus by default; tests pass a
/// temporary folder). The program may delete files only under <see cref="Store"/> and <see cref="Thumbs"/>.
/// </summary>
public sealed class ArtefactusPaths
{
    public const string DataFolderName = "Artefactus";

    public ArtefactusPaths(string root)
    {
        if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("The data root is empty.", nameof(root));
        Root = Path.GetFullPath(root);
    }

    public static ArtefactusPaths Default() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolderName));

    public string Root { get; }

    public string Database => Path.Combine(Root, "artefactus.db");

    public string Settings => Path.Combine(Root, "settings.json");

    public string Secrets => Path.Combine(Root, "secrets");

    public string Store => Path.Combine(Root, "store");

    public string Thumbs => Path.Combine(Root, "thumbs");

    public string Logs => Path.Combine(Root, "logs");

    /// <summary>The private profile of the hidden Edge that takes thumbnails.</summary>
    public string EdgeProfile => Path.Combine(Root, "edge-profile");

    public string ArtifactFolder(string id) => Path.Combine(Store, id);

    public string WorkingFolder(string id) => Path.Combine(Store, id, "current");

    public string VersionsFolder(string id) => Path.Combine(Store, id, "versions");

    public string VersionZip(string id, int version) => Path.Combine(VersionsFolder(id), $"v{version:D4}.zip");

    /// <summary>The sharp thumbnail of a version (1280x800, from a screenshot taken at twice the pixel density).</summary>
    public string Thumbnail(string id, int version) => Path.Combine(Thumbs, $"{id}-v{version:D4}-hd.png");

    /// <summary>The small thumbnail of a version made before 0.1.14 (480x300); still removed with its version.</summary>
    public string LegacyThumbnail(string id, int version) => Path.Combine(Thumbs, $"{id}-v{version:D4}.png");
}
