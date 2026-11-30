using System.Runtime.InteropServices;

namespace Artefactus.Desktop.Tests;

/// <summary>
/// The guards that keep the program running after an error. The window procedure guard is tested with real Windows
/// windows (message-only, so nothing is ever seen): their procedure throws like a handler inside Avalonia would.
/// </summary>
public class CrashGuardTests
{
    delegate nint WindowProcedure(nint window, uint message, nint wParam, nint lParam);

    const uint WmApp = 0x8000;
    const uint WmEcho = 0x8001;
    static int _classes;

    sealed class ThrowingWindow : IDisposable
    {
        readonly WindowProcedure _procedure;
        readonly string _class;

        public ThrowingWindow(string classPrefix)
        {
            _procedure = (window, message, wParam, lParam) => message switch
            {
                WmApp => throw new InvalidOperationException("thrown inside a window procedure"),
                WmEcho => wParam + 1,
                _ => DefWindowProc(window, message, wParam, lParam),
            };
            _class = classPrefix + Environment.ProcessId + "-" + Interlocked.Increment(ref _classes);
            var description = new WndClassEx
            {
                Size = (uint)Marshal.SizeOf<WndClassEx>(),
                WndProc = Marshal.GetFunctionPointerForDelegate(_procedure),
                Instance = GetModuleHandle(null),
                ClassName = _class,
            };
            Assert.NotEqual(0, RegisterClassEx(ref description));
            Handle = CreateWindowEx(0, _class, null, 0, 0, 0, 0, 0, -3 /* HWND_MESSAGE */, 0, description.Instance, 0);
            Assert.NotEqual(0, Handle);
        }

        public nint Handle { get; private set; }

        public void Dispose()
        {
            if (Handle != 0) DestroyWindow(Handle);
            Handle = 0;
            UnregisterClass(_class, GetModuleHandle(null));
            GC.KeepAlive(_procedure);
        }
    }

    [Fact]
    public void An_error_inside_a_guarded_window_procedure_is_reported_and_the_message_returns()
    {
        if (!OperatingSystem.IsWindows()) return;
        var caught = new List<(Exception Error, uint Message)>();
        using var guard = WindowProcedureGuard.Install(name => name.StartsWith("ArtefactusGuardTest", StringComparison.Ordinal),
            (error, message) => caught.Add((error, message)));
        Assert.NotNull(guard);

        using var window = new ThrowingWindow("ArtefactusGuardTest");
        Assert.Equal(1, guard!.Count);

        // Sent on the same thread: without the guard the exception would come out of SendMessage.
        Assert.Equal(0, SendMessage(window.Handle, WmApp, 0, 0));
        var (error, message) = Assert.Single(caught);
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(WmApp, message);

        // An ordinary message still reaches the real procedure and its answer comes back.
        Assert.Equal(42, SendMessage(window.Handle, WmEcho, 41, 0));

        // Sent by another thread: Windows itself calls the procedure while this thread reads its messages, the way it
        // calls it for an activation. Without the guard this ends the whole process.
        nint answer = -1;
        var sender = new Thread(() => answer = SendMessage(window.Handle, WmApp, 0, 0));
        sender.Start();
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (sender.IsAlive && DateTime.UtcNow < until)
        {
            while (PeekMessage(out var pending, 0, 0, 0, 1)) DispatchMessage(ref pending);
            Thread.Sleep(5);
        }

        Assert.False(sender.IsAlive);
        Assert.Equal(0, answer);
        Assert.Equal(2, caught.Count);

        window.Dispose();
        Assert.Equal(0, guard.Count);
    }

    [Fact]
    public void A_window_of_another_class_is_left_alone_and_its_error_comes_through()
    {
        if (!OperatingSystem.IsWindows()) return;
        var caught = 0;
        using var guard = WindowProcedureGuard.Install(name => name.StartsWith("ArtefactusGuardTest", StringComparison.Ordinal),
            (_, _) => caught++);
        using var window = new ThrowingWindow("SomebodyElse");
        Assert.Equal(0, guard!.Count);
        Assert.Throws<InvalidOperationException>(() => SendMessage(window.Handle, WmApp, 0, 0));
        Assert.Equal(0, caught);
    }

    [Fact]
    public void Windows_that_exist_already_are_guarded_too_and_get_their_procedure_back_when_the_guard_goes()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var window = new ThrowingWindow("ArtefactusGuardTest");
        var caught = 0;
        using (var guard = WindowProcedureGuard.Install(name => name.StartsWith("ArtefactusGuardTest", StringComparison.Ordinal),
                   (_, _) => caught++))
        {
            Assert.Equal(1, guard!.Count);
            Assert.Equal(0, SendMessage(window.Handle, WmApp, 0, 0));
            Assert.Equal(1, caught);
        }

        Assert.Throws<InvalidOperationException>(() => SendMessage(window.Handle, WmApp, 0, 0));
    }

    [Fact]
    public void A_caught_error_is_counted_and_reporting_never_throws()
    {
        var before = CrashGuard.Caught;
        var seen = new List<string>();
        void OnReported(string where, Exception _) => seen.Add(where);
        CrashGuard.Reported += OnReported;
        try
        {
            // Never thrown, so it has no stack; and one thrown a hundred times from the same place.
            CrashGuard.Report("test place", new InvalidOperationException("no stack"));
            for (var i = 0; i < 100; i++)
            {
                try
                {
                    throw new FormatException("again");
                }
                catch (FormatException e)
                {
                    CrashGuard.Report("test place", e);
                }
            }
        }
        finally
        {
            CrashGuard.Reported -= OnReported;
        }

        Assert.Equal(101, seen.Count(s => s == "test place"));
        Assert.True(CrashGuard.Caught - before >= 101);
    }

    [Fact]
    public void The_message_loop_is_entered_again_after_an_error_and_ends_when_exit_is_asked()
    {
        using var exit = new CancellationTokenSource();
        var rounds = 0;
        CrashGuard.RunLoop(
            start: () => throw new InvalidOperationException("the loop ended with an error"),
            started: () => true,
            exitRequested: exit.Token,
            again: _ =>
            {
                if (++rounds < 3) throw new InvalidOperationException("and again");
                exit.Cancel();
            });
        Assert.Equal(3, rounds);
    }

    [Fact]
    public void An_error_before_the_application_is_set_up_is_a_failed_start()
    {
        using var exit = new CancellationTokenSource();
        Assert.Throws<InvalidOperationException>(() => CrashGuard.RunLoop(
            start: () => throw new InvalidOperationException("could not set up"),
            started: () => false,
            exitRequested: exit.Token,
            again: _ => Assert.Fail("a failed start must not be retried")));
    }

    [Fact]
    public void A_loop_that_cannot_run_at_all_gives_up()
    {
        using var exit = new CancellationTokenSource();
        var rounds = 0;
        Assert.Throws<InvalidOperationException>(() => CrashGuard.RunLoop(
            start: () => throw new InvalidOperationException("first"),
            started: () => true,
            exitRequested: exit.Token,
            again: _ =>
            {
                rounds++;
                throw new InvalidOperationException("always");
            }));
        Assert.Equal(20, rounds);
    }

    [Fact]
    public void The_command_line_knows_a_start_by_windows_after_a_crash()
    {
        Assert.True(StartupOptions.TryParse(["--recovered", "--background"], out var options, out _));
        Assert.True(options.Recovered);
        Assert.True(options.Background);
        Assert.True(StartupOptions.TryParse([], out var plain, out _));
        Assert.False(plain.Recovered);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WndClassEx
    {
        public uint Size;
        public uint Style;
        public nint WndProc;
        public int ClsExtra;
        public int WndExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public string? MenuName;
        public string ClassName;
        public nint IconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Message
    {
        public nint Window;
        public uint Id;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern ushort RegisterClassEx(ref WndClassEx description);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool UnregisterClass(string className, nint instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint CreateWindowEx(uint exStyle, string className, string? title, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(nint window);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    static extern nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    static extern bool PeekMessage(out Message message, nint window, uint min, uint max, uint remove);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    static extern nint DispatchMessage(ref Message message);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern nint GetModuleHandle(string? name);
}
