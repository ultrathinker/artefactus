using System.Diagnostics;
using System.Globalization;

namespace Artefactus.Desktop;

/// <summary>
/// Screenshots with the Edge that ships with Windows, run headless and hidden with its own profile under the data root:
/// <c>msedge --headless=new --screenshot</c>. Each run has a time limit; on timeout only the processes of that run are
/// stopped (on Windows they are held in a job object of their own).
/// </summary>
public sealed class EdgeThumbnailCapturer : IThumbnailCapturer
{
    readonly string? _edge;
    readonly string _profile;
    readonly TimeSpan _timeout;

    public EdgeThumbnailCapturer(string? edgePath, string profileFolder, TimeSpan? timeout = null)
    {
        _edge = edgePath;
        _profile = profileFolder;
        _timeout = timeout ?? TimeSpan.FromSeconds(20);
    }

    public bool IsAvailable => _edge is not null && File.Exists(_edge);

    /// <summary>The usual places of msedge.exe; null when Edge is not installed.</summary>
    public static string? FindEdge()
    {
        var candidates = new List<string>();
        foreach (var folder in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                 })
        {
            if (!string.IsNullOrEmpty(folder)) candidates.Add(Path.Combine(folder, "Microsoft", "Edge", "Application", "msedge.exe"));
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe");
                if (key?.GetValue(null) is string registered) candidates.Add(registered.Trim('"'));
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // The usual folders are enough.
            }
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>The command line of one screenshot (tests check it).</summary>
    public IReadOnlyList<string> Arguments(Uri url, string outputPng, int virtualTimeBudgetMs) =>
    [
        "--headless=new",
        "--disable-gpu",
        "--mute-audio",
        "--hide-scrollbars",
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-extensions",
        "--disable-sync",
        "--user-data-dir=" + _profile,
        "--window-size=1280,800",
        // Twice the pixel density: a 2560x1600 screenshot, scaled down to a sharp thumbnail.
        "--force-device-scale-factor=2",
        // Light, as the window shows every page (WebView2Hardening): headless Edge would follow the dark Windows theme.
        "--blink-settings=preferredColorScheme=1",
        "--virtual-time-budget=" + virtualTimeBudgetMs.ToString(CultureInfo.InvariantCulture),
        "--screenshot=" + outputPng,
        url.AbsoluteUri,
    ];

    public async Task<bool> CaptureAsync(Uri url, string outputPng, int virtualTimeBudgetMs, CancellationToken ct)
    {
        if (!IsAvailable) return false;
        Directory.CreateDirectory(_profile);
        if (OperatingSystem.IsWindows()) return await CaptureInJobAsync(url, outputPng, virtualTimeBudgetMs, ct).ConfigureAwait(false);
        var start = new ProcessStartInfo(_edge!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(outputPng) ?? _profile,
        };
        foreach (var argument in Arguments(url, outputPng, virtualTimeBudgetMs)) start.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = start };
        if (!process.Start()) return false;
        // Edge writes progress lines; they are read and dropped so its pipes never fill up.
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            StopOwnTree(process);
            if (ct.IsCancellationRequested) throw;
            AppLog.Warn("Edge did not finish a thumbnail in time; its process was stopped.");
            return false;
        }

        return File.Exists(outputPng) && new FileInfo(outputPng).Length > 0;
    }

    /// <summary>
    /// The msedge.exe that is started exits at once and leaves the work to processes it starts itself; all of them run in a
    /// job object of this launch, which tells when the last one ended and stops exactly them on a timeout.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    async Task<bool> CaptureInJobAsync(Uri url, string outputPng, int virtualTimeBudgetMs, CancellationToken ct)
    {
        using var job = JobProcess.Start(_edge!, Arguments(url, outputPng, virtualTimeBudgetMs),
            Path.GetDirectoryName(outputPng) ?? _profile);
        bool finished;
        try
        {
            finished = await job.WaitForAllAsync(_timeout, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            job.TerminateAll();
            throw;
        }

        if (!finished)
        {
            job.TerminateAll();
            AppLog.Warn("Edge did not finish a thumbnail in time; the processes of that run were stopped.");
            return false;
        }

        return File.Exists(outputPng) && new FileInfo(outputPng).Length > 0;
    }

    static void StopOwnTree(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            AppLog.Warn("The thumbnail Edge could not be stopped: " + e.Message);
        }
    }
}
