namespace Artefactus.Core;

/// <summary>The owner's settings, saved as settings.json in the data folder. Unknown or missing values fall back to these defaults.</summary>
public sealed record ArtefactusSettings
{
    public const int DefaultMcpPort = 39300;
    public const int DefaultContentPort = 39301;

    /// <summary>Listen on all interfaces so agents on other machines of the local network can use the MCP server (they need the token).</summary>
    public bool AllowLan { get; init; } = true;

    public int McpPort { get; init; } = DefaultMcpPort;

    /// <summary>The loopback-only port that serves artifacts to the viewer as http://&lt;id&gt;.localhost:&lt;port&gt;/.</summary>
    public int ContentPort { get; init; } = DefaultContentPort;

    public bool Autostart { get; init; } = true;

    public bool Notifications { get; init; } = true;

    /// <summary>An artifact not opened or published for this many days is archived (its working folder is dropped; the last version zip stays).</summary>
    public int ArchiveAfterDays { get; init; } = 14;

    /// <summary>At most this many previous versions are kept per artifact.</summary>
    public int KeepVersions { get; init; } = 40;

    /// <summary>Previous versions older than this are removed. The current version is always kept.</summary>
    public int KeepVersionDays { get; init; } = 30;

    /// <summary>Trashed artifacts are removed for good after this many days.</summary>
    public int TrashDays { get; init; } = 30;

    public string MainStyle { get; init; } = "artefactus";

    public double LeftPaneWidth { get; init; } = 320;

    public WindowPlacement? Window { get; init; }

    /// <summary>Where the owner left off: the shown artifact and how far the feed and the page were scrolled.</summary>
    public LastPlace? Place { get; init; }

    /// <summary>The two header panels are hidden (a double click on one of them); the round menu button brings them back.</summary>
    public bool HeadersHidden { get; init; }
}

public sealed record WindowPlacement(int X, int Y, double Width, double Height, bool Maximized);

/// <summary>The artifact shown when the window was last closed, the scroll offset of the feed and of its page.</summary>
public sealed record LastPlace(string? ArtifactId, double FeedOffset, double PageOffset);
