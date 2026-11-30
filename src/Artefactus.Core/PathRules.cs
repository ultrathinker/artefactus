namespace Artefactus.Core;

/// <summary>
/// The rules for file paths inside an artifact (relative, forward slashes) and the guards around the file system: nothing
/// leaves its root, no reserved Windows names, no reparse points followed, deletion only strictly inside an allowed root.
/// </summary>
public static class PathRules
{
    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        "COM¹", "COM²", "COM³", "LPT¹", "LPT²", "LPT³",
    };

    static readonly char[] InvalidChars = ['<', '>', ':', '"', '|', '?', '*'];

    /// <summary>File names the shell creates on its own; they are never part of an artifact.</summary>
    static readonly HashSet<string> ShellFiles = new(StringComparer.OrdinalIgnoreCase) { "Thumbs.db", "desktop.ini", ".DS_Store" };

    /// <summary>
    /// Checks a relative path of a file inside an artifact and returns it with forward slashes. Refused: empty, absolute
    /// (leading slash, drive, UNC), empty segments, "." and "..", invalid characters, reserved device names (also with an
    /// extension), segments ending with a dot or a space, paths longer than <see cref="StoreLimits.MaxFullPath"/>.
    /// </summary>
    public static bool TryNormalize(string? path, out string normalized, out string? error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "The path is empty.";
            return false;
        }

        var text = path.Replace('\\', '/');
        if (text.StartsWith('/'))
        {
            error = $"The path '{path}' is absolute; use a path relative to the artifact folder, like 'index.html' or 'img/chart.png'.";
            return false;
        }

        if (text.Length >= 2 && text[1] == ':')
        {
            error = $"The path '{path}' names a drive; use a path relative to the artifact folder.";
            return false;
        }

        var segments = text.Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0)
            {
                error = $"The path '{path}' has an empty segment (a double or trailing slash).";
                return false;
            }

            if (segment is "." or "..")
            {
                error = $"The path '{path}' uses '.' or '..'; paths must stay inside the artifact folder.";
                return false;
            }

            if (segment.Length > 255)
            {
                error = $"A name in '{path}' is longer than 255 characters.";
                return false;
            }

            if (segment.EndsWith('.') || segment.EndsWith(' '))
            {
                error = $"The name '{segment}' ends with a dot or a space, which Windows does not keep.";
                return false;
            }

            foreach (var c in segment)
            {
                if (c < 32 || Array.IndexOf(InvalidChars, c) >= 0)
                {
                    error = $"The name '{segment}' contains a character Windows does not allow in file names.";
                    return false;
                }
            }

            var dot = segment.IndexOf('.');
            var stem = (dot >= 0 ? segment[..dot] : segment).TrimEnd(' ');
            if (Reserved.Contains(stem))
            {
                error = $"The name '{segment}' is a reserved Windows device name.";
                return false;
            }
        }

        normalized = string.Join('/', segments);
        if (normalized.Length > StoreLimits.MaxFullPath)
        {
            error = $"The path '{path}' is too long.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>True for a file the shell drops into folders by itself (Thumbs.db, desktop.ini).</summary>
    public static bool IsShellFile(string name) => ShellFiles.Contains(name);

    /// <summary>The full path of a normalized relative path inside <paramref name="root"/>, or null when it would leave the root or exceed the length limit.</summary>
    public static string? Resolve(string root, string normalizedRelative)
    {
        var rootFull = Path.GetFullPath(root);
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(rootFull, normalizedRelative.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        if (!IsStrictlyInside(rootFull, full)) return null;
        return full.Length > StoreLimits.MaxFullPath ? null : full;
    }

    /// <summary>True when <paramref name="candidate"/> lies strictly below <paramref name="root"/> (both are made full first).</summary>
    public static bool IsStrictlyInside(string root, string candidate)
    {
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(candidate);
        return full.Length > rootFull.Length && full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the path itself or any folder between it and <paramref name="root"/> is a reparse point (symbolic link, junction).</summary>
    public static bool CrossesReparsePoint(string root, string full)
    {
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(full));
        while (current.Length > rootFull.Length)
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                // Not there (yet): nothing to follow.
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return true;
            }

            var parent = Path.GetDirectoryName(current);
            if (parent is null || parent.Length >= current.Length) break;
            current = parent;
        }

        return false;
    }

    /// <summary>
    /// Deletes a file or a folder (recursively, without following reparse points) only when its full path lies strictly
    /// inside one of <paramref name="allowedRoots"/>. Anything else throws: the program never deletes outside its store.
    /// </summary>
    public static void DeleteInside(IReadOnlyList<string> allowedRoots, string target)
    {
        var full = Path.GetFullPath(target);
        if (!allowedRoots.Any(root => IsStrictlyInside(root, full)))
            throw new InvalidOperationException($"Refusing to delete '{full}': it is outside the store.");

        if (File.Exists(full))
        {
            var attributes = File.GetAttributes(full);
            if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(full, attributes & ~FileAttributes.ReadOnly);
            File.Delete(full);
            return;
        }

        if (!Directory.Exists(full)) return;
        if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
        {
            // A junction or a link to a folder: remove the link, never what it points to.
            Directory.Delete(full, recursive: false);
            return;
        }

        foreach (var entry in new DirectoryInfo(full).EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo) DeleteInside(allowedRoots, entry.FullName);
            else
            {
                if ((entry.Attributes & FileAttributes.ReadOnly) != 0) entry.Attributes &= ~FileAttributes.ReadOnly;
                entry.Delete();
            }
        }

        Directory.Delete(full, recursive: false);
    }
}
