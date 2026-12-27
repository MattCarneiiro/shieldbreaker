using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ShieldBreaker.Host;

/// <summary>
/// Holds one process and everything it starts in a Windows job object, so a stop also reaches children whose
/// parent already exited. Windows ends the job if the Host dies while it holds it. A child started in the instant
/// before the assignment can stay outside the job.
/// </summary>
internal sealed class ProcessTree : IDisposable
{
    private const int ExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;

    private readonly Process process;
    private readonly SafeFileHandle? job;

    private ProcessTree(Process process, SafeFileHandle? job)
    {
        this.process = process;
        this.job = job;
    }

    internal static ProcessTree Attach(Process process)
    {
        if (!OperatingSystem.IsWindows()) return new(process, null);
        var job = CreateJobObject(IntPtr.Zero, null);
        if (!job.IsInvalid && SetLimit(job, KillOnJobClose))
        {
            try
            {
                if (AssignProcessToJobObject(job, process.SafeHandle)) return new(process, job);
            }
            catch (InvalidOperationException) { /* The process already exited. */ }
        }
        job.Dispose();
        return new(process, null);
    }

    internal void Kill()
    {
        if (job is { IsClosed: false }) TerminateJobObject(job, 1);
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or AggregateException
            or NotSupportedException)
        {
            // It exited while being stopped.
        }
    }

    /// <summary>Lets processes that the finished command left behind, such as build servers, keep running.</summary>
    internal void Release()
    {
        if (job is { IsClosed: false }) SetLimit(job, 0);
        Dispose();
    }

    public void Dispose() => job?.Dispose();

    private static bool SetLimit(SafeFileHandle job, uint flags)
    {
        var limits = new ExtendedLimits { Basic = new BasicLimits { LimitFlags = flags } };
        return SetInformationJobObject(job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int informationClass,
        ref ExtendedLimits information, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);
}
