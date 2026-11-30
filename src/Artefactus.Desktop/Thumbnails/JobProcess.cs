using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Artefactus.Desktop;

/// <summary>
/// A hidden process started inside a Windows job object of its own. Edge hands its work to processes it starts itself
/// and the first one exits at once, so "the process ended" says nothing; the job does: it holds every process of that
/// launch, reports when the last one has ended, and on a timeout stops exactly those processes and no other.
/// Closing the job stops whatever is still running in it.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class JobProcess : IDisposable
{
    const uint CreateSuspended = 0x00000004;
    const uint CreateNoWindow = 0x08000000;
    const uint CreateUnicodeEnvironment = 0x00000400;
    const int StartfUseShowWindow = 0x00000001;
    const short SwHide = 0;
    const int JobObjectBasicAccountingInformation = 1;
    const int JobObjectExtendedLimitInformation = 9;
    const uint JobObjectLimitKillOnJobClose = 0x00002000;

    readonly nint _job;
    nint _process;
    bool _disposed;

    JobProcess(nint job, nint process)
    {
        _job = job;
        _process = process;
    }

    /// <summary>Starts <paramref name="executable"/> hidden and suspended, puts it into a new job, then lets it run.</summary>
    public static JobProcess Start(string executable, IReadOnlyList<string> arguments, string workingDirectory)
    {
        var job = CreateJobObject(0, null);
        if (job == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "The job object could not be created.");
        try
        {
            var limits = new JobObjectExtendedLimitInformationData { BasicLimitInformation = { LimitFlags = JobObjectLimitKillOnJobClose } };
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref limits, Marshal.SizeOf<JobObjectExtendedLimitInformationData>()))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "The job object could not be limited.");

            var startup = new StartupInfo
            {
                cb = Marshal.SizeOf<StartupInfo>(),
                dwFlags = StartfUseShowWindow,
                wShowWindow = SwHide,
            };
            var commandLine = new StringBuilder(CommandLine.Quote(executable));
            foreach (var argument in arguments) commandLine.Append(' ').Append(CommandLine.Quote(argument));
            if (!CreateProcess(executable, commandLine, 0, 0, false, CreateSuspended | CreateNoWindow | CreateUnicodeEnvironment, 0,
                    workingDirectory, ref startup, out var info))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "The process could not be started.");

            try
            {
                if (!AssignProcessToJobObject(job, info.hProcess))
                {
                    var error = Marshal.GetLastWin32Error();
                    TerminateProcess(info.hProcess, 1);
                    CloseHandle(info.hProcess);
                    throw new Win32Exception(error, "The process could not be put into its job.");
                }

                ResumeThread(info.hThread);
            }
            finally
            {
                CloseHandle(info.hThread);
            }

            return new JobProcess(job, info.hProcess);
        }
        catch
        {
            CloseHandle(job);
            throw;
        }
    }

    /// <summary>How many processes of this launch are still running.</summary>
    public int ActiveProcesses
    {
        get
        {
            if (!QueryInformationJobObject(_job, JobObjectBasicAccountingInformation, out var data, Marshal.SizeOf<JobObjectBasicAccountingInformationData>(), 0))
                return 0;
            return (int)data.ActiveProcesses;
        }
    }

    /// <summary>Waits until every process of the launch has ended; false when the time ran out first.</summary>
    public async Task<bool> WaitForAllAsync(TimeSpan timeout, CancellationToken ct)
    {
        var until = DateTime.UtcNow + timeout;
        while (ActiveProcesses > 0)
        {
            if (DateTime.UtcNow >= until) return false;
            await Task.Delay(100, ct).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Stops every process of this launch (and only those).</summary>
    public void TerminateAll() => TerminateJobObject(_job, 1);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_process != 0)
        {
            CloseHandle(_process);
            _process = 0;
        }

        // The job stops whatever is still running in it when its last handle goes.
        CloseHandle(_job);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public nint lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInformation
    {
        public nint hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JobObjectExtendedLimitInformationData
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JobObjectBasicAccountingInformationData
    {
        public long TotalUserTime, TotalKernelTime, ThisPeriodTotalUserTime, ThisPeriodTotalKernelTime;
        public uint TotalPageFaultCount, TotalProcesses, ActiveProcesses, TotalTerminatedProcesses;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern nint CreateJobObject(nint attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetInformationJobObject(nint job, int infoClass, ref JobObjectExtendedLimitInformationData info, int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool QueryInformationJobObject(nint job, int infoClass, out JobObjectBasicAccountingInformationData info, int length, nint returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool TerminateJobObject(nint job, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcess(string application, StringBuilder commandLine, nint processAttributes, nint threadAttributes,
        bool inheritHandles, uint flags, nint environment, string currentDirectory, ref StartupInfo startup, out ProcessInformation info);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint ResumeThread(nint thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool TerminateProcess(nint process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(nint handle);
}

/// <summary>Builds Windows command lines.</summary>
internal static class CommandLine
{
    /// <summary>Quotes one argument by the rules of CommandLineToArgvW.</summary>
    public static string Quote(string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0) return argument;
        var result = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            if (c == '"')
            {
                result.Append('\\', backslashes * 2 + 1).Append('"');
                backslashes = 0;
                continue;
            }

            result.Append('\\', backslashes).Append(c);
            backslashes = 0;
        }

        result.Append('\\', backslashes * 2).Append('"');
        return result.ToString();
    }
}
