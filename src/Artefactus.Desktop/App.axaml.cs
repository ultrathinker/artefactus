using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Artefactus.Desktop;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>The desktop shell, built by the composition root once Avalonia is ready; null in tests.</summary>
    public static Func<DesktopShell>? ShellFactory { get; set; }

    /// <summary>True for a start from the tray only (autostart): the window waits for a click on the icon.</summary>
    public static bool StartInTrayOnly { get; set; }

    /// <summary>The running shell; disposed after the desktop loop ends.</summary>
    public static DesktopShell? Shell { get; private set; }

    /// <summary>Windows started this run after the program ended unexpectedly.</summary>
    public static bool Recovered { get; set; }

    /// <summary>The command line for a restart by Windows after a crash, without the part about the window.</summary>
    public static string RestartArguments { get; set; } = "--recovered";

    /// <summary>The application is set up and its message loop runs: an error from now on is not a failed start.</summary>
    public static bool Running { get; private set; }

    static readonly CancellationTokenSource Exit = new();

    /// <summary>Cancelled when the application is asked to end (Quit in the tray).</summary>
    public static CancellationToken ExitRequested => Exit.Token;

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && ShellFactory is { } factory)
        {
            // The window hides to the tray; only Quit ends the application.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.Exit += (_, _) => Exit.Cancel();
            var shell = factory();
            Shell = shell;
            shell.Start();
            if (!StartInTrayOnly) shell.ShowMain(null);
            Running = true;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
