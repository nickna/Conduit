using System.Runtime.InteropServices;

// Used only in separate, instrumented blocks. Both runtimes load the same
// native profiler. Any callback error or failed calibration invalidates the run.
internal sealed record AllocationCounter(long Bytes, long CalibrationBytes, long CalibrationThreadBytes)
{
    private delegate long ReadCounter();

    private static readonly IntPtr Library = NativeLibrary.Load(
        Environment.GetEnvironmentVariable("CORECLR_PROFILER_PATH")!);
    private static ReadCounter Bind(string name) => Marshal.GetDelegateForFunctionPointer<ReadCounter>(
        NativeLibrary.GetExport(Library, name));
    private static readonly ReadCounter ProcessBytes = Bind("ProcessBytes");
    private static readonly ReadCounter ThreadBytes = Bind("ThreadBytes");
    private static readonly ReadCounter Errors = Bind("Errors");
    private static readonly (long Profiled, long Managed) Calibration = Calibrate();

    private static (long, long) Calibrate()
    {
        // Warm JIT and interop stubs before comparing thread-local counters.
        _ = Probe();
        var (profiled, managed) = Probe();
        if (profiled <= 0 || profiled != managed)
            throw new InvalidOperationException($"Allocation probe disagrees with thread counter ({profiled}, {managed}).");
        return (profiled, managed);
    }

    private static (long, long) Probe()
    {
        long before = ThreadBytes(), managed = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1024; i++)
        {
            GC.KeepAlive(new byte[i]);
            GC.KeepAlive(new string('x', i));
        }
        GC.KeepAlive(new byte[100_001]);
        GC.KeepAlive(GC.AllocateArray<byte>(100_003, pinned: true));
        return (ThreadBytes() - before, GC.GetAllocatedBytesForCurrentThread() - managed);
    }

    internal static AllocationCounter Capture()
    {
        long bytes = ProcessBytes();
        if (Errors() != 0 || bytes <= 0) throw new InvalidOperationException("Incomplete allocation callbacks.");
        return new(bytes, Calibration.Profiled, Calibration.Managed);
    }
}
