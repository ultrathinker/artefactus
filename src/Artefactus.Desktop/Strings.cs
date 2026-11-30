using System.Globalization;

namespace Artefactus.Desktop;

/// <summary>Every text of the interface, in one place for a later translation.</summary>
public static class Strings
{
    public const string AppName = "Artefactus";

    // Feed
    public const string Untitled = "Untitled";
    public const string UnknownAuthor = "unknown agent";
    public const string ToTopTooltip = "Back to the top";
    public const string SearchPlaceholder = "Search";
    public const string FiltersTooltip = "Filters";
    public const string StylesTooltip = "Styles";
    public const string SettingsTooltip = "Settings";
    public const string ProjectPicker = "Project";
    public const string CategoryPicker = "Category";
    public const string TagPicker = "Tag";
    public const string AnyValue = "Any";
    public const string RemoveFilterTooltip = "Remove this filter";
    public const string DraftBadge = "Draft";
    public const string ArchivedTooltip = "Archived: opening it unpacks the last version";
    public const string UnreadTooltip = "Not viewed yet";
    public const string EmptyFeedTitle = "No artefacts yet";
    public const string EmptyFeedText =
        "Agents publish here through the MCP server. You can also drop an .html file or a folder onto this window.";
    public const string NothingMatches = "Nothing matches these filters.";
    public const string ClearFilters = "Clear filters";
    public const string LoadingMore = "Loading…";
    public const string DropHint = "Drop .html files or folders to import them";

    // Viewer
    public const string NothingSelectedTitle = "Pick an artefact";
    public const string NothingSelectedText = "Select a card on the left. Up and Down (or J and K) move through the feed.";
    public const string PreviousTooltip = "Newer (Up or K)";
    public const string NextTooltip = "Older (Down or J)";
    public const string OpenInBrowserTooltip = "Open in the browser";
    public const string OpenFolderTooltip = "Open the folder";
    public const string CopyPathTooltip = "Copy the folder path";
    public const string TrashTooltip = "Delete the artifact: it moves to the trash (Delete)";
    public const string DeleteVersionTooltip = "Delete this version";
    public const string EditTitleTooltip = "Click to rename";
    public const string AddProject = "+ project";
    public const string AddCategory = "+ category";
    public const string AddTag = "+ tag";
    public const string NoCategory = "No category";
    public const string ProjectTooltip = "Project: click to change";
    public const string CategoryTooltip = "Category: click to change";
    public const string TagTooltip = "Click to remove this tag";
    public const string CurrentVersion = "current";
    public const string DraftVersionLabel = "Draft · live";
    public const string VersionRemoved = "removed";
    public const string VersionsTooltip = "Versions";
    public const string BlockedPrefix = "The page tried to open ";
    public const string OpenInBrowser = "Open in browser";
    public const string Dismiss = "Dismiss";
    public const string PathCopied = "Path copied";
    public static string IdCopied(string id) => "Artifact ID copied, paste it to an AI agent to talk about this artifact: " + id;
    public const string RecoveredNotice = "Artefactus ended unexpectedly and was started again; the error is in the log (Settings, About).";
    public const string FullScreenTooltip = "The page on the whole screen (F11)";
    public const string ExitFullScreenTooltip = "Back to the window (F11)";
    public const string ShowPanelsTooltip = "Show the panels (a double click on an empty place of a panel hides them)";
    public const string CloseNoticeTooltip = "Close (closes by itself when the circle is full)";
    public const string CopyIdTooltip = "Copy the artifact ID, to tell an AI agent which artifact you mean";
    public const string TrashTitle = "Delete the artifact";
    public const string TrashConfirm = "Delete";
    public const string DeleteVersionTitle = "Delete the version";
    public const string DeleteVersionConfirm = "Delete version";
    public const string Cancel = "Cancel";
    public const string WebViewMissing =
        "The page cannot be shown: the Microsoft Edge WebView2 runtime is missing. Use \"Open in the browser\" instead.";

    // Styles gallery
    public const string StylesHeader = "Styles";
    public const string BackToFeed = "Back to the feed";
    public const string MainStyleBadge = "Main style";
    public const string MakeMainStyle = "Make main style";
    public const string MainStyleHint = "Agents get the rules and templates of the main style.";
    public const string NoStyles = "No style packs were found next to the program.";

    // Tray and notices
    public const string TrayOpen = "Open";
    public const string TraySettings = "Settings";
    public const string TrayPause = "Pause notifications";
    public const string TrayQuit = "Quit";
    public const string ToastNew = "New artefact";
    public const string ToastCloseTooltip = "Close";

    // Settings
    public const string SettingsTitle = "Artefactus settings";
    public const string TabGeneral = "General";
    public const string TabNetwork = "Network";
    public const string TabCategories = "Categories";
    public const string TabStyles = "Styles";
    public const string TabTrash = "Trash";
    public const string TabAbout = "About";
    public const string StartWithWindows = "Start with Windows";
    public const string ShowNotifications = "Show a notice for every new artefact";
    public const string ArchiveAfter = "Archive artefacts not opened for (days)";
    public const string KeepVersions = "Keep at most this many versions";
    public const string KeepVersionDays = "Keep previous versions for (days)";
    public const string TrashDays = "Empty the trash after (days)";
    public const string DataFolder = "Data folder";
    public const string Open = "Open";
    public const string AllowLan = "Let agents on other machines of the local network connect";
    public const string McpPort = "MCP port";
    public const string Apply = "Apply";
    public const string Token = "Access token for the network";
    public const string Show = "Show";
    public const string Hide = "Hide";
    public const string Copy = "Copy";
    public const string Regenerate = "New token";
    public const string RegenerateQuestion =
        "Agents on other machines will need the new token. Make a new one?";
    public const string ForPatchbay = "For Patchbay on this machine";
    public const string ForNetworkAgents = "For agents on other machines";
    public const string Test = "Test";
    public const string FirewallTitle = "Firewall (run once in an administrator terminal)";
    public const string ServerRunning = "The MCP server is running.";
    public const string ServerStopped = "The MCP server is not running.";
    public const string NewCategory = "New category";
    public const string Add = "Add";
    public const string Rename = "Rename";
    public const string Delete = "Delete";
    public const string MergeInto = "Merge into";
    public const string Merge = "Merge";
    public const string DeleteCategoryTitle = "Delete the category";
    public const string MainStyle = "Main style";
    public const string BrowseStyles = "Browse templates in the main window";
    public const string Restore = "Restore";
    public const string DeleteForever = "Delete forever";
    public const string DeleteForeverTitle = "Delete for good";
    public const string TrashEmpty = "The trash is empty.";
    public const string AboutText = "A local home for the HTML artefacts of your agents.";
    public const string UpdatesSection = "Updates";
    public const string CheckForUpdates = "Check for updates";
    public const string InstallUpdate = "Download and install";
    public const string UpdateIdle = "Artefactus looks for a new version only when you ask: it reads the releases of the project on GitHub.";
    public const string UpdateChecking = "Looking at the releases on GitHub...";
    public const string UpdateBusy = "An update is being looked for or downloaded already.";
    public const string UpdateNotInstalled =
        "This copy was not set up by the installer, so it cannot update itself. The new versions are on the releases page of the project.";

    public static string UpdateLatest(string version) => $"Artefactus {version} is the latest version.";

    public static string UpdateAvailable(string version, long bytes) =>
        $"Version {version} is available ({Math.Max(1, (int)Math.Round(bytes / 1048576.0))} MB).";

    public static string UpdateDownloading(int percent) => $"Downloading: {percent} %";

    public static string UpdateInstalling(string version) =>
        $"Version {version} is downloaded. Artefactus closes, puts it in place and starts again.";

    public static string UpdateInstalledQuietly(string version) => $"Version {version} is downloaded and is put in place now.";

    public static string UpdateFailed(string reason) => $"The update did not work: {reason}";
    public const string StylePackLicenses = "Style packs";

    public static string StoreReadFailed(string reason) => "The store could not be read: " + reason;

    public static string ActionFailed(string reason) => "That did not work: " + reason;

    public static string StylesUnavailable(string reason) => "The style packs could not be read: " + reason;

    public static string TrashQuestion(string title) =>
        $"Do you really want to delete the artifact \"{title}\"? It moves to the trash and can be restored from Settings > Trash.";

    /// <summary><paramref name="goesBackTo"/> is the version that becomes the current one when the current one is deleted.</summary>
    public static string DeleteVersionQuestion(int version, string title, int? goesBackTo) =>
        goesBackTo is { } back
            ? $"Do you really want to delete version v{version} of \"{title}\"? It is the current one: the artifact goes back to v{back}. This cannot be undone."
            : $"Do you really want to delete version v{version} of \"{title}\"? This cannot be undone.";

    public static string VersionDeleted(int version) => $"Version v{version} was deleted.";

    /// <summary>The tick box of the question about an old version: clear all of them at once.</summary>
    public static string DeleteOldVersionsOption(int count, int current) =>
        $"Delete all {count} old versions, keep only the current v{current}";

    public static string OldVersionsDeleted(int count, int current) =>
        $"{count} old {(count == 1 ? "version was" : "versions were")} deleted; v{current} stays.";

    public static string DeleteCategoryQuestion(string name, int count) => count == 0
        ? $"Delete the category \"{name}\"?"
        : $"Delete the category \"{name}\"? Its {Count(count, "artefact", "artefacts")} stay, without a category.";

    public static string DeleteForeverQuestion(string title) => $"Delete \"{title}\" and all its versions for good? This cannot be undone.";

    public static string ToastUpdated(int version) => "New version v" + version.ToString(CultureInfo.InvariantCulture);

    public static string TrayTooltip(int unread) => unread switch
    {
        0 => AppName,
        _ => AppName + " · " + Count(unread, "new artefact", "new artefacts"),
    };

    public static string Count(int count, string one, string many) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + (count == 1 ? one : many);

    public static string Version(string version) => "Version " + version;

    public static string ImportSummary(int imported, IReadOnlyList<string> rejected, IReadOnlyList<string> failed)
    {
        var parts = new List<string>();
        if (imported > 0) parts.Add("Imported " + Count(imported, "artefact", "artefacts") + ".");
        if (rejected.Count > 0) parts.Add("Skipped (only .html files and folders): " + string.Join(", ", rejected) + ".");
        if (failed.Count > 0) parts.Add("Failed: " + string.Join("; ", failed) + ".");
        return parts.Count == 0 ? "Nothing to import." : string.Join(" ", parts);
    }

    public static string CategoryRow(string name, int count) => name + "  (" + count.ToString(CultureInfo.InvariantCulture) + ")";
}
