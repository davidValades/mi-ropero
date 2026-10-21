using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// The smoke child joins before running any fixture. Its descendants inherit the job,
// so KILL_ON_JOB_CLOSE still cleans them up after the root process has already exited.
internal sealed partial class ReleaseProcessJob : IDisposable
{
    private const string Variable = "WARDROBE_RELEASE_JOB";
    private readonly SafeFileHandle _job;
    private ReleaseProcessJob(SafeFileHandle job) => _job = job;
    public static ReleaseProcessJob Create(ProcessStartInfo start)
    {
        var name = "Local\\WardrobeRelease-" + Guid.NewGuid().ToString("N");
        var job = CreateJobObjectW(0, name);
        if (job.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            // Layout and flags follow jobapi2.h / winnt.h, not a guessed packed representation.
            // https://learn.microsoft.com/windows/win32/api/winnt/ns-winnt-jobobject_extended_limit_information
            var limits = new ExtendedLimits { Basic = new BasicLimits { LimitFlags = 0x2000 } };
            if (Marshal.SizeOf<ExtendedLimits>() != (IntPtr.Size == 8 ? 144 : 112)) throw new InvalidOperationException("Incorrect native job layout");
            if (SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()) == 0)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            start.Environment[Variable] = name;
            return new(job);
        }
        catch { job.Dispose(); throw; }
    }
    public static void JoinInherited()
    {
        var name = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrEmpty(name)) return;
        if (!name.StartsWith("Local\\WardrobeRelease-", StringComparison.Ordinal)) throw new InvalidOperationException("Invalid release job");
        using var job = OpenJobObjectW(0x1 | 0x4, 0, name);
        if (job.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        using var process = Process.GetCurrentProcess();
        if (IsProcessInJob(process.SafeHandle, job, out var alreadyJoined) == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
        if (alreadyJoined == 0 && AssignProcessToJobObject(job, process.SafeHandle) == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }
    public void Dispose() => _job.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long ProcessTime, JobTime;
        public uint LimitFlags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint Priority, Scheduling;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters { public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateJobObjectW(nint attributes, string name);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle OpenJobObjectW(uint access, int inherit, string name);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int SetInformationJobObject(SafeFileHandle job, int informationClass, ref ExtendedLimits limits, uint length);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int IsProcessInJob(SafeProcessHandle process, SafeFileHandle job, out int result);
}
