using Artefactus.Core;
using Avalonia;
using Velopack;

namespace Artefactus.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // An installed copy is started by Velopack, which runs its install and update hooks before anything else exists.
        // Before an uninstall only the Run key value of this application is taken back.
        var velopack = VelopackApp.Build();
        if (OperatingSystem.IsWindows()) velopack.OnBeforeUninstallFastCallback(_ => RemoveAutostartOnUninstall());
        velopack.Run();

        if (!StartupOptions.TryParse(args, out var options, out var error))
        {
            Console.Error.WriteLine(error);
            Console.Error.Write(StartupOptions.Usage);
            return 2;
        }

        if (options.ShowVersion)
        {
            Console.WriteLine(SettingsViewModel.AppVersion);
            return 0;
        }

        ArtefactusPaths paths;
        try
        {
            paths = options.DataRoot is null ? ArtefactusPaths.Default() : new ArtefactusPaths(options.DataRoot);
            Directory.CreateDirectory(paths.Root);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("The data folder cannot be used: " + e.Message);
            return 2;
        }

        AppLog.Initialize(paths.Logs);
        // From here on an error is logged and the program goes on (CrashGuard has the whole picture).
        CrashGuard.GuardProcess();

        using var guard = SingleInstanceGuard.TryAcquire(paths.Root);
        if (guard is null) return HandOff(options, paths);
        if (options.Update) return UpdateWithoutWindow();
        if (options.Import is { } import) return ImportWithoutWindow(import, paths);
        return RunDesktop(options, paths);
    }

    static int RunDesktop(StartupOptions options, ArtefactusPaths paths)
    {
        AppBootstrap? bootstrap = null;
        try
        {
            bootstrap = AppBootstrap.StartAsync(paths, options.DataRoot is not null).GetAwaiter().GetResult();
            App.ShellFactory = bootstrap.CreateShell;
            App.StartInTrayOnly = options.Background;
            App.Recovered = options.Recovered;
            // What Windows starts again after a crash: the same data folder; the shell adds whether the window was open.
            App.RestartArguments = options.DataRoot is null ? "--recovered" : "--recovered --data \"" + options.DataRoot + "\"";
            if (options.Recovered) AppLog.Warn("Artefactus was started again by Windows after it ended unexpectedly; see the errors above.");
            // The window procedures of this thread are guarded before Avalonia makes its first window. The dispatcher is
            // guarded after setup (touching it before the platform is set up breaks its main loop).
            using var windows = CrashGuard.GuardWindows();
            var builder = BuildAvaloniaApp().AfterSetup(_ => CrashGuard.GuardDispatcher());
            CrashGuard.RunLoop(() => builder.StartWithClassicDesktopLifetime([]), () => App.Running, App.ExitRequested,
                token => Avalonia.Threading.Dispatcher.UIThread.MainLoop(token));
            return 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("Artefactus could not start.", e);
            Console.Error.WriteLine("Artefactus could not start: " + e.Message);
            return 1;
        }
        finally
        {
            App.Shell?.Dispose();
            bootstrap?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();

    /// <summary>A second start: the running copy shows its window, does the import or updates itself, and this process ends.</summary>
    static int HandOff(StartupOptions options, ArtefactusPaths paths)
    {
        var request = options.Update ? new InstanceRequest(InstanceRequest.Update)
            : options.Import is { } import ? InstanceRequest.ForImport(import)
            : new InstanceRequest(InstanceRequest.Show);
        // An update downloads the whole package before it answers.
        var timeout = options.Update ? TimeSpan.FromMinutes(30) : options.Import is null ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(5);
        var response = InstanceChannelClient.SendAsync(InstanceChannelServer.PipeNameFor(paths.Root), request, timeout)
            .GetAwaiter().GetResult();
        if (response is null)
        {
            Console.Error.WriteLine("Another copy of Artefactus holds this data folder but does not answer.");
            return 3;
        }

        if (!string.IsNullOrEmpty(response.Message))
            (response.Ok ? Console.Out : Console.Error).WriteLine(response.Message);
        return response.Ok ? 0 : 1;
    }

    /// <summary>--update with no copy running: the newer version is downloaded and put in place; nothing is started.</summary>
    static int UpdateWithoutWindow()
    {
        try
        {
            var updater = new VelopackUpdater();
            if (!updater.IsInstalledCopy)
            {
                Console.Error.WriteLine(Strings.UpdateNotInstalled);
                return 1;
            }

            var found = updater.CheckAsync().GetAwaiter().GetResult();
            if (found is null)
            {
                AppLog.Info("No newer version in the releases.");
                Console.Out.WriteLine(Strings.UpdateLatest(SettingsViewModel.AppVersion));
                return 0;
            }

            updater.DownloadAsync(found, _ => { }).GetAwaiter().GetResult();
            updater.ApplyAfterExit(found, restart: false, []);
            AppLog.Info("Version " + found.Version + " is downloaded; the updater puts it in place.");
            Console.Out.WriteLine(Strings.UpdateInstalledQuietly(found.Version));
            return 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("The update failed.", e);
            Console.Error.WriteLine(Strings.UpdateFailed(e.Message));
            return 1;
        }
    }

    /// <summary>--import with no copy running: the store is opened here, the import is done, and nothing else starts.</summary>
    static int ImportWithoutWindow(ImportCommand import, ArtefactusPaths paths)
    {
        try
        {
            var settings = new JsonSettingsStore(paths);
            using var store = ArtifactStore.OpenAsync(paths, settings).GetAwaiter().GetResult();
            var response = CommandLineImport.RunAsync(store, import).GetAwaiter().GetResult();
            (response.Ok ? Console.Out : Console.Error).WriteLine(response.Message);
            return response.Ok ? 0 : 1;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("The import failed.", e);
            Console.Error.WriteLine("The import failed: " + e.Message);
            return 1;
        }
    }

    static void RemoveAutostartOnUninstall()
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var argument in Environment.GetCommandLineArgs())
            if (string.Equals(argument, "--data", StringComparison.Ordinal)) return;
        try
        {
            new RegistryRunKey().Write(WindowsAutostart.RunName, null);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // The uninstall goes on when the value cannot be removed.
        }
    }
}
