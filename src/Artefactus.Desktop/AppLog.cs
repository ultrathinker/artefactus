using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>
/// The desktop's lines in the program journal of the core (logs/app-yyyy-MM-dd.log), marked "desktop:" so they can be told
/// apart. Writing never throws; before <see cref="Initialize"/> the lines go nowhere (tests keep no journal).
/// </summary>
public static class AppLog
{
    public static void Initialize(string folder) => Log.Initialize(folder);

    public static void Info(string message) => Log.Info("desktop: " + message);

    /// <summary>A detailed line for the debug log (debug-*.log).</summary>
    public static void Debug(string message) => Log.Debug("desktop: " + message);

    public static void Warn(string message) => Log.Warn("desktop: " + message);

    public static void Error(string message, Exception? error = null) => Log.Error("desktop: " + message, error);
}
