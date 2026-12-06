using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

// Lab only, compiled solely with AccountRetiredHeaps=true. These are private
// CoreCLR fields, not a supported runtime API. Reject every unreviewed binary.
internal readonly record struct HeapTotals(int Active, int Maximum, long Changes, long ActiveBytes, long RetiredBytes);
internal sealed record RetiredHeapEvidence(string RuntimeSha256, HeapTotals Before, HeapTotals After);

internal static class RetiredHeapCounter
{
    private sealed record Layout(string Hash, nint Base, int Active, int Maximum, int Heaps, int Changes, int Soh, int Uoh);
    private static readonly Lazy<Layout> Runtime = new(Resolve);

    private static Layout Resolve()
    {
        if (!OperatingSystem.IsLinux() || Environment.Version.ToString() != "10.0.15" ||
            !GCSettings.IsServerGC || !Environment.Is64BitProcess)
            throw new NotSupportedException("Require the pinned Linux .NET 10.0.15 Server GC runtime.");
        using var process = Process.GetCurrentProcess();
        var module = process.Modules.Cast<ProcessModule>().Single(m => m.ModuleName == "libcoreclr.so");
        using var file = File.OpenRead(module.FileName);
        string hash = Convert.ToHexStringLower(SHA256.HashData(file));
        // GNU build IDs, matching Microsoft symbol hashes and reproduction
        // commands are recorded in Allocation/README.md.
        return (RuntimeInformation.ProcessArchitecture, hash) switch
        {
            (Architecture.X64, "c2a641051bb6c968fa7beacaa396c6f3ff8c0e578f6bc375678464f060c8d9cc") =>
                new(hash, module.BaseAddress, 0x6d5788, 0x6d578c, 0x6d5790, 0x6d66f0, 0x34c8, 0x34d0),
            (Architecture.Arm64, "4e15e86e5478de62779a7ccd9546665230aaa1d41ce91cfcbd4ab026df1fa754") =>
                new(hash, module.BaseAddress, 0x6c2708, 0x6c270c, 0x6c2710, 0x6c3650, 0x34d0, 0x34d8),
            _ => throw new NotSupportedException($"Unknown CoreCLR image {hash}")
        };
    }

    private static HeapTotals Read(Layout layout)
    {
        long changes = Marshal.ReadInt64(layout.Base, layout.Changes);
        int active = Marshal.ReadInt32(layout.Base, layout.Active);
        int maximum = Marshal.ReadInt32(layout.Base, layout.Maximum);
        nint heaps = Marshal.ReadIntPtr(layout.Base, layout.Heaps);
        if (active < 1 || maximum < active || maximum > 1024 || changes < 0 || heaps == 0)
            throw new InvalidOperationException("Invalid Server GC heap inventory.");
        long live = 0, retired = 0;
        checked
        {
            for (int i = 0; i < maximum; i++)
            {
                nint heap = Marshal.ReadIntPtr(heaps, i * IntPtr.Size);
                if (heap == 0) throw new InvalidOperationException("Missing Server GC heap.");
                long soh = Marshal.ReadInt64(heap, layout.Soh);
                long uoh = Marshal.ReadInt64(heap, layout.Uoh);
                if (soh < 0 || uoh < 0) throw new InvalidOperationException("Invalid heap allocation totals.");
                if (i < active) live += soh + uoh;
                else retired += soh + uoh;
            }
        }
        return new(active, maximum, changes, live, retired);
    }

    internal static (long Raw, RetiredHeapEvidence? Evidence) Capture()
    {
        if (Environment.Version.ToString() == "11.0.0" && GCSettings.IsServerGC)
            return (GC.GetTotalAllocatedBytes(precise: true), null);
        var layout = Runtime.Value;
        var before = Read(layout);
        long raw = GC.GetTotalAllocatedBytes(precise: true);
        var after = Read(layout);
        if (before.Changes != after.Changes || before.Active != after.Active || before.Maximum != after.Maximum ||
            before.RetiredBytes != after.RetiredBytes || after.ActiveBytes < before.ActiveBytes ||
            raw < 0 || raw > after.ActiveBytes)
            throw new InvalidOperationException("Unstable or inconsistent heap evidence around precise allocation read.");
        return (raw, new(layout.Hash, before, after));
    }
}
