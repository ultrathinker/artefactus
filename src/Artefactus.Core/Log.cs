using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Artefactus.Core;

/// <summary>
/// Daily log files in the logs folder: <c>app-yyyy-MM-dd.log</c> for the program and <c>calls-yyyy-MM-dd.log</c> with one
/// line per MCP tool call. Lines never hold artifact content; bearer tokens are scrubbed. The program does not remove old
/// files (it deletes only inside its store and thumbnails folders).
/// </summary>
public static class Log
{
    static readonly object Gate = new();
    static readonly Encoding Utf8 = new UTF8Encoding(false);
    static readonly Regex Bearer = new(@"Bearer\s+[A-Za-z0-9._~+/=-]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    static string? _folder;
    static IClock _clock = SystemClock.Instance;

    /// <summary>The folder the log writes to, or null before <see cref="Initialize"/>.</summary>
    public static string? Folder
    {
        get
        {
            lock (Gate) return _folder;
        }
    }

    /// <summary>Points the log at a folder (normally <see cref="ArtefactusPaths.Logs"/>).</summary>
    public static void Initialize(string folder, IClock? clock = null)
    {
        lock (Gate)
        {
            _folder = Path.GetFullPath(folder);
            _clock = clock ?? SystemClock.Instance;
        }
    }

    /// <summary>Initializes the log only when nobody did it before; the store calls it so that a host without its own setup still logs.</summary>
    public static void InitializeIfUnset(string folder)
    {
        lock (Gate)
        {
            _folder ??= Path.GetFullPath(folder);
        }
    }

    /// <summary>All log files together stay under this size; the oldest go first.</summary>
    public const long MaxTotalBytes = 50L * 1024 * 1024;

    /// <summary>Log files older than this are removed.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    static DateTimeOffset _lastPrune = DateTimeOffset.MinValue;
    static long _writtenSincePrune;

    public static void Info(string message) => Write("app-", "INFO", message, null);

    /// <summary>
    /// A detailed line for finding what happened (the window, the focus, the selection, the page, the corners); written
    /// to debug-*.log so the app log stays short.
    /// </summary>
    public static void Debug(string message) => Write("debug-", "DEBUG", message, null);

    /// <summary>
    /// Removes log files older than <see cref="MaxAge"/>, then the oldest files while all of them together are larger
    /// than <see cref="MaxTotalBytes"/>. Only *.log files directly in the log folder are touched. Runs by itself at start,
    /// once an hour and after every few megabytes written.
    /// </summary>
    public static void Prune()
    {
        lock (Gate) PruneLocked();
    }

    static void PruneLocked()
    {
        var folder = _folder;
        if (folder is null || !Directory.Exists(folder)) return;
        try
        {
            var now = _clock.UtcNow;
            _lastPrune = now;
            _writtenSincePrune = 0;
            var files = new DirectoryInfo(folder).GetFiles("*.log", SearchOption.TopDirectoryOnly)
                .Where(f => f.Name.StartsWith("app-", StringComparison.Ordinal) || f.Name.StartsWith("debug-", StringComparison.Ordinal) ||
                            f.Name.StartsWith("calls-", StringComparison.Ordinal))
                .OrderBy(f => f.LastWriteTimeUtc)
                .ToList();
            foreach (var file in files.Where(f => now - new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero) > MaxAge).ToList())
            {
                file.Delete();
                files.Remove(file);
            }

            var total = files.Sum(f => f.Length);
            // The newest file is kept even when it alone is too large: it holds what is happening now.
            while (total > MaxTotalBytes && files.Count > 1)
            {
                total -= files[0].Length;
                files[0].Delete();
                files.RemoveAt(0);
            }
        }
        catch
        {
            // A log problem must never stop the application.
        }
    }

    public static void Warn(string message) => Write("app-", "WARN", message, null);

    public static void Error(string message, Exception? error = null) => Write("app-", "ERROR", message, error);

    /// <summary>One line of the calls log: who called which tool on which artifact and how it ended. Never content.</summary>
    public static void Call(string line) => Write("calls-", "CALL", line, null);

    public static string Scrub(string text) => string.IsNullOrEmpty(text) ? text : Bearer.Replace(text, "Bearer <redacted>");

    static void Write(string prefix, string level, string message, Exception? error)
    {
        lock (Gate)
        {
            var folder = _folder;
            if (folder is null) return;
            try
            {
                var now = _clock.UtcNow;
                Directory.CreateDirectory(folder);
                var name = prefix + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log";
                var line = string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd'T'HH:mm:ss.fff'Z'} {1,-5} {2}", now, level,
                    message.Replace('\r', ' ').Replace('\n', ' '));
                if (error is not null) line += Environment.NewLine + error;
                var text = Scrub(line) + Environment.NewLine;
                File.AppendAllText(Path.Combine(folder, name), text, Utf8);
                _writtenSincePrune += text.Length;
                if (now - _lastPrune > TimeSpan.FromHours(1) || _writtenSincePrune > 4L * 1024 * 1024) PruneLocked();
            }
            catch
            {
                // A log problem must never stop the application.
            }
        }
    }
}
