using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace Artefactus.Desktop;

/// <summary>
/// Keeps the program running when something goes wrong: an error is written to the log and the program goes on. Every
/// way an exception can end a .NET desktop process has its own guard here:
/// <list type="bullet">
/// <item>work queued to the window thread (layout, timers, posted calls): <see cref="GuardDispatcher"/>;</item>
/// <item>the window procedures (clicks, keys, activation, sizing): <see cref="GuardWindows"/>;</item>
/// <item>the message loop itself: <see cref="RunLoop"/> starts it again;</item>
/// <item>other threads (thread pool, timers, async void) and forgotten tasks: <see cref="GuardProcess"/>.</item>
/// </list>
/// What no code can catch inside the process (a crash in native code, a stack overflow) ends it; for that Windows is
/// asked to start the program again (<see cref="RestartByWindows"/>).
/// </summary>
internal static class CrashGuard
{
    /// <summary>The same error is written in full this many times, then only counted.</summary>
    const int FullReports = 3;

    static readonly object Gate = new();
    static readonly Dictionary<string, int> Seen = new(StringComparer.Ordinal);
    static int _caught;

    /// <summary>How many errors were caught and survived since the start.</summary>
    public static int Caught => Volatile.Read(ref _caught);

    /// <summary>Called with every caught error (tests).</summary>
    internal static event Action<string, Exception>? Reported;

    /// <summary>
    /// Writes a caught error to the log. The same error (type, place, top of its stack) is written in full a few times
    /// and then only counted, so an error on every mouse move cannot flood the log. Never throws.
    /// </summary>
    public static void Report(string where, Exception error)
    {
        try
        {
            Interlocked.Increment(ref _caught);
            int times;
            var key = where + "|" + error.GetType().FullName + "|" + FirstLine(error.StackTrace);
            lock (Gate)
            {
                Seen.TryGetValue(key, out times);
                Seen[key] = ++times;
            }

            if (times <= FullReports) AppLog.Error("An error in " + where + " was caught; the program goes on.", error);
            else if (IsPowerOfTen(times))
                AppLog.Warn("The same error in " + where + " was caught " + times + " times: " + error.GetType().Name + ": " + error.Message);
            Reported?.Invoke(where, error);
        }
        catch
        {
            // Reporting must never be the thing that ends the program.
        }
    }

    static string FirstLine(string? stack)
    {
        if (string.IsNullOrEmpty(stack)) return string.Empty;
        var end = stack.IndexOf('\n');
        return (end < 0 ? stack : stack[..end]).Trim();
    }

    static bool IsPowerOfTen(int value)
    {
        while (value >= 10 && value % 10 == 0) value /= 10;
        return value == 1;
    }

    /// <summary>
    /// Errors outside the window thread: an exception that nobody catches on a thread, in the thread pool, in a timer
    /// or in an async void method is reported and that piece of work ends, not the process; a task that failed with
    /// nobody looking is reported too. The last-chance event stays for what cannot be survived.
    /// </summary>
    public static void GuardProcess()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppLog.Error("An error could not be caught" + (e.IsTerminating ? "; the program ends." : "."), e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Report("a background task", e.Exception);
            e.SetObserved();
        };
        try
        {
            ExceptionHandling.SetUnhandledExceptionHandler(error =>
            {
                Report("a background thread", error);
                return true;
            });
        }
        catch (InvalidOperationException)
        {
            // Already set in this process.
        }
    }

    /// <summary>Work queued to the window thread: the error is reported and the queue goes on.</summary>
    public static void GuardDispatcher()
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Report("the window (queued work)", e.Exception);
            e.Handled = true;
        };
    }

    /// <summary>
    /// The window procedures of the calling thread (call it on the window thread before any window exists): every
    /// window Avalonia or the application creates is guarded by <see cref="WindowProcedureGuard"/>.
    /// </summary>
    public static IDisposable? GuardWindows() => WindowProcedureGuard.Install(
        static name => name.StartsWith("Avalonia", StringComparison.Ordinal) || name.StartsWith("Artefactus", StringComparison.Ordinal),
        static (error, message) => Report("a window procedure (message 0x" + message.ToString("X4") + ")", error));

    /// <summary>
    /// Runs the message loop until <paramref name="exitRequested"/> is cancelled. <paramref name="start"/> runs the loop
    /// the first time (it also sets the application up: an error before <paramref name="started"/> says true is a failed
    /// start and is thrown on). Should the loop end with an error later, the error is reported and the loop is entered
    /// again with the same windows; only a loop that fails again and again at once gives up.
    /// </summary>
    public static void RunLoop(Action start, Func<bool> started, CancellationToken exitRequested, Action<CancellationToken> again)
    {
        try
        {
            start();
            return;
        }
        catch (Exception e) when (started() && !exitRequested.IsCancellationRequested)
        {
            Report("the message loop", e);
        }

        var failures = new Queue<DateTime>();
        while (!exitRequested.IsCancellationRequested)
        {
            try
            {
                again(exitRequested);
            }
            catch (Exception e)
            {
                Report("the message loop", e);
                failures.Enqueue(DateTime.UtcNow);
                while (failures.Count > 0 && DateTime.UtcNow - failures.Peek() > TimeSpan.FromSeconds(10)) failures.Dequeue();
                // A loop that cannot run at all: ending is better than spinning.
                if (failures.Count >= 20) throw;
            }
        }
    }

    // ---------------------------------------------------------------- restart by Windows

    const int RestartNoPatch = 4;
    const int RestartNoReboot = 8;

    /// <summary>
    /// Asks Windows to start the program again with <paramref name="arguments"/> if the process ends by a crash or is
    /// closed while not responding (Windows does it only for a process that ran a minute or longer, so a program that
    /// cannot start does not loop). Call it again to change the arguments, or with null to take the request back. True
    /// when Windows took the request.
    /// </summary>
    public static bool RestartByWindows(string? arguments)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            // Null takes the request back: the program is ending on purpose.
            if (arguments is null) return UnregisterApplicationRestart() == 0;
            var result = RegisterApplicationRestart(arguments, RestartNoPatch | RestartNoReboot);
            if (result != 0) AppLog.Warn("Windows did not take the request to restart the program after a crash: 0x" + result.ToString("X8"));
            return result == 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int RegisterApplicationRestart(string? commandLine, int flags);

    [DllImport("kernel32.dll")]
    static extern int UnregisterApplicationRestart();
}
