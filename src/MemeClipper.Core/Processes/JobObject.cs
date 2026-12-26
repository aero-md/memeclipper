using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MemeClipper.Core.Processes;

/// <summary>
/// Job Windows fermé avec son handle : si l'appli plante, le système ferme le handle et tue tout l'arbre.
/// Un job par lancement permet aussi de tuer les petits-enfants (yt-dlp lance ffmpeg et deno).
/// </summary>
internal sealed class JobObject : IDisposable
{
    private const int ExtendedLimitInformation = 9;
    private const int BasicAccountingInformation = 1;
    private const uint KillOnJobClose = 0x2000;

    private readonly SafeFileHandle _handle;

    public JobObject()
    {
        _handle = CreateJobObjectW(IntPtr.Zero, null);
        var info = new ExtendedLimits { Basic = { LimitFlags = KillOnJobClose } };
        if (_handle.IsInvalid
            || !SetInformationJobObject(_handle, ExtendedLimitInformation, ref info, (uint)Marshal.SizeOf<ExtendedLimits>()))
            throw new InvalidOperationException($"Job Object : erreur {Marshal.GetLastPInvokeError()}");
    }

    public bool TryAssign(Process process)
    {
        try { return AssignProcessToJobObject(_handle, process.SafeHandle); }
        catch (InvalidOperationException) { return false; }
    }

    public void Terminate() => TerminateJobObject(_handle, 1);

    /// <summary>Attend la mort réelle de l'arbre, sinon ses fichiers sont encore verrouillés.</summary>
    public async Task WaitEmptyAsync(TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (ActiveProcesses() > 0 && watch.Elapsed < timeout)
            await Task.Delay(20).ConfigureAwait(false);
    }

    public uint ActiveProcesses() =>
        QueryInformationJobObject(_handle, BasicAccountingInformation, out var info,
            (uint)Marshal.SizeOf<Accounting>(), IntPtr.Zero) ? info.ActiveProcesses : 0;

    public void Dispose() => _handle.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct Accounting
    {
        public long TotalUserTime, TotalKernelTime, PeriodUserTime, PeriodKernelTime;
        public uint TotalPageFaults, TotalProcesses, ActiveProcesses, TerminatedProcesses;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref ExtendedLimits info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int infoClass, out Accounting info, uint length, IntPtr returned);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);
}
