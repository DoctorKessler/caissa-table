using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Caissa.Core.Dialogue;

/// <summary>
/// Windows job object that terminates every assigned child when its handle
/// closes. <see cref="LocalLlmServer"/> keeps one for the life of the game
/// process, so an owned llama.cpp child cannot outlive a crash or forced quit.
/// </summary>
internal sealed class ChildProcessJob : IDisposable
{
    private const uint KillOnJobClose = 0x00002000;
    private const int ExtendedLimitInformation = 9;

    private IntPtr _handle;

    private ChildProcessJob(IntPtr handle) => _handle = handle;

    /// <summary>
    /// Create the job, or a no-op instance when the platform is not Windows or
    /// the kernel rejects the configuration.
    /// </summary>
    public static ChildProcessJob Create()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ChildProcessJob(IntPtr.Zero);
        }

        var handle = CreateJobObjectW(IntPtr.Zero, null);
        if (handle == IntPtr.Zero)
        {
            return new ChildProcessJob(IntPtr.Zero);
        }

        var information = new JobObjectExtendedLimitInformation
        {
            BasicLimitInformation = new JobObjectBasicLimitInformation
            {
                LimitFlags = KillOnJobClose,
            },
        };
        var length = (uint)Marshal.SizeOf<JobObjectExtendedLimitInformation>();
        if (!SetInformationJobObject(
                handle,
                ExtendedLimitInformation,
                ref information,
                length))
        {
            CloseHandle(handle);
            return new ChildProcessJob(IntPtr.Zero);
        }

        return new ChildProcessJob(handle);
    }

    /// <summary>
    /// Put a running child in the job. False means the OS refused; the caller
    /// still has the graceful <c>StopAsync</c> path, but the hard-exit guarantee
    /// does not apply.
    /// </summary>
    public bool Assign(Process process)
    {
        if (_handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return AssignProcessToJobObject(_handle, process.Handle);
        }
        catch (Exception)
        {
            // The child may have exited between Start and Assign.
            return false;
        }
    }

    /// <summary>Close the job; Windows terminates any surviving assigned child.</summary>
    public void Dispose()
    {
        if (_handle == IntPtr.Zero)
        {
            return;
        }

        CloseHandle(_handle);
        _handle = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(
        IntPtr job,
        int informationClass,
        ref JobObjectExtendedLimitInformation information,
        uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
