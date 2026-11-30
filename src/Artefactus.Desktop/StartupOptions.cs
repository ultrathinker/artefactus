namespace Artefactus.Desktop;

/// <summary>A command line import: copy a file or folder into the store and publish it.</summary>
public sealed record ImportCommand(string Path, string? Title, string? Project, string? Category, IReadOnlyList<string> Tags);

/// <summary>The command line of the application.</summary>
public sealed record StartupOptions
{
    public const string Usage =
        "Usage: Artefactus [--background] [--data <folder>]\n" +
        "       Artefactus --import <file.html|folder> [--title <text>] [--project <name>] [--category <name>] [--tags a,b]\n" +
        "       Artefactus --update\n" +
        "       Artefactus --version\n" +
        "  --background  start in the tray without the window (used by Start with Windows)\n" +
        "  --data        keep the data in this folder instead of %LOCALAPPDATA%\\Artefactus\n" +
        "  --import      copy an .html file or a folder into the store and publish it; a running copy does the import\n" +
        "  --update      look for a newer version in the releases on GitHub and install it; a running copy does it and starts again\n" +
        "  --version     print the version and exit\n";

    public bool ShowVersion { get; init; }

    public bool Background { get; init; }

    /// <summary>Look for a newer version and install it (the same as the button in the settings).</summary>
    public bool Update { get; init; }

    /// <summary>Windows started the program again after it ended unexpectedly (see CrashGuard.RestartByWindows).</summary>
    public bool Recovered { get; init; }

    /// <summary>The data root of this run; null means the default one.</summary>
    public string? DataRoot { get; init; }

    public ImportCommand? Import { get; init; }

    public static bool TryParse(IReadOnlyList<string> args, out StartupOptions options, out string? error)
    {
        var parsed = new StartupOptions();
        string? importPath = null, title = null, project = null, category = null;
        List<string>? tags = null;
        var importOnly = new List<string>();
        options = parsed;

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--version":
                    parsed = parsed with { ShowVersion = true };
                    break;
                case "--recovered":
                    parsed = parsed with { Recovered = true };
                    break;
                case "--background":
                    parsed = parsed with { Background = true };
                    break;
                case "--update":
                    parsed = parsed with { Update = true };
                    break;
                case "--data":
                    if (!TakeValue(args, ref i, out var data)) return Fail(arg, "a folder", out error);
                    parsed = parsed with { DataRoot = data };
                    break;
                case "--import":
                    if (!TakeValue(args, ref i, out importPath)) return Fail(arg, "a file or folder", out error);
                    break;
                case "--title":
                    if (!TakeValue(args, ref i, out title)) return Fail(arg, "a text", out error);
                    importOnly.Add(arg);
                    break;
                case "--project":
                    if (!TakeValue(args, ref i, out project)) return Fail(arg, "a name", out error);
                    importOnly.Add(arg);
                    break;
                case "--category":
                    if (!TakeValue(args, ref i, out category)) return Fail(arg, "a name", out error);
                    importOnly.Add(arg);
                    break;
                case "--tags":
                    if (!TakeValue(args, ref i, out var list)) return Fail(arg, "a comma separated list", out error);
                    tags = list!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
                    importOnly.Add(arg);
                    break;
                default:
                    // Velopack passes its own switches to hooks; they are handled before this parser runs.
                    if (arg.StartsWith("--veloapp", StringComparison.OrdinalIgnoreCase)) break;
                    error = $"Unknown argument '{arg}'.";
                    return false;
            }
        }

        if (importPath is null && importOnly.Count > 0)
        {
            error = importOnly[0] + " only goes with --import.";
            return false;
        }

        if (parsed.Update && (importPath is not null || parsed.Background))
        {
            error = "--update goes alone (with --data when the data is in another folder).";
            return false;
        }

        if (importPath is not null)
        {
            if (parsed.Background)
            {
                error = "--import and --background do not go together.";
                return false;
            }

            parsed = parsed with { Import = new ImportCommand(importPath, title, project, category, tags ?? []) };
        }

        options = parsed;
        error = null;
        return true;
    }

    static bool TakeValue(IReadOnlyList<string> args, ref int i, out string? value)
    {
        if (i + 1 >= args.Count || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            value = null;
            return false;
        }

        value = args[++i];
        return true;
    }

    static bool Fail(string argument, string what, out string? error)
    {
        error = $"{argument} needs {what}.";
        return false;
    }
}
