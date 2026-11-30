using System.Runtime.Versioning;

namespace Artefactus.Desktop;

/// <summary>Start with Windows as the settings see it.</summary>
public interface IAutostart
{
    bool IsEnabled { get; }

    /// <summary>Throws <see cref="InvalidOperationException"/> when this copy may not register itself (not installed).</summary>
    void Set(bool enabled);

    /// <summary>Whether this copy may register itself at all (an installed copy with the default data folder).</summary>
    bool CanRegister { get; }
}

/// <summary>The few values of the current user's Run key; a test stands in for the registry with a dictionary.</summary>
public interface IRunKey
{
    string? Read(string name);

    /// <summary>Writes a value, or removes it when <paramref name="value"/> is null.</summary>
    void Write(string name, string? value);
}

/// <summary><c>HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run</c>.</summary>
[SupportedOSPlatform("windows")]
public sealed class RegistryRunKey : IRunKey
{
    const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public string? Read(string name)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunPath);
        return key?.GetValue(name) as string;
    }

    public void Write(string name, string? value)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunPath);
        if (value is null) key.DeleteValue(name, throwOnMissingValue: false);
        else key.SetValue(name, value);
    }
}

/// <summary>
/// The Run key value "Artefactus" and nothing else. It is written only for an installed copy (never for a build folder or a
/// custom data folder); removing it is always allowed.
/// </summary>
public sealed class WindowsAutostart : IAutostart
{
    public const string RunName = "Artefactus";

    readonly IRunKey _runKey;
    readonly Func<bool> _mayRegister;
    readonly Func<string?> _executablePath;

    public WindowsAutostart(IRunKey runKey, Func<bool> mayRegister, Func<string?> executablePath)
    {
        _runKey = runKey;
        _mayRegister = mayRegister;
        _executablePath = executablePath;
    }

    public bool IsEnabled => _runKey.Read(RunName) is not null;

    public bool CanRegister => _mayRegister();

    public void Set(bool enabled)
    {
        if (!enabled)
        {
            _runKey.Write(RunName, null);
            return;
        }

        var executable = _executablePath();
        if (!_mayRegister() || string.IsNullOrEmpty(executable))
            throw new InvalidOperationException("Only an installed copy can start with Windows.");
        _runKey.Write(RunName, string.Concat("\"", executable, "\" --background"));
    }

    /// <summary>
    /// True when the program runs from the <c>current</c> folder of a Velopack install: the <c>packages</c> folder or the
    /// updater sits next to it. A copy started from a build folder is not installed.
    /// </summary>
    public static bool IsInstalledCopy(string folder)
    {
        var current = new DirectoryInfo(Path.TrimEndingDirectorySeparator(folder));
        if (!string.Equals(current.Name, "current", StringComparison.OrdinalIgnoreCase)) return false;
        if (current.Parent is not { } root) return false;
        return Directory.Exists(Path.Combine(root.FullName, "packages")) || File.Exists(Path.Combine(root.FullName, "Update.exe"));
    }

    /// <summary>Keeps the Run key in step with the saved choice; an uninstalled or custom copy is never registered.</summary>
    public static void Align(bool wanted, IAutostart autostart)
    {
        try
        {
            if (wanted == autostart.IsEnabled) return;
            if (wanted && !autostart.CanRegister) return;
            autostart.Set(wanted);
        }
        catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException or System.Security.SecurityException
                                      or IOException)
        {
            AppLog.Warn("Start with Windows could not follow the saved choice: " + e.Message);
        }
    }
}
