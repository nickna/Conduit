using System.Runtime.InteropServices;
using System.Text.Json;

// Outside the measured service. Compare an independent sum of thread-local
// allocations against the process delta across busy and quiet intervals.
var attempts = new List<object>();
bool exercised = false;
_ = RetiredHeapCounter.Capture();
for (int round = 0; round < 12 && !exercised; round++)
{
    long threadTotal = 0;
    var start = RetiredHeapCounter.Capture();
    var workers = Enumerable.Range(0, Math.Min(16, 2 * Environment.ProcessorCount)).Select(_ => new Thread(() =>
    {
        long initial = GC.GetAllocatedBytesForCurrentThread();
        var survivors = new byte[8192][];
        for (int i = 0; i < 300_000; i++)
            survivors[i % survivors.Length] = new byte[256 + i % 1024];
        GC.KeepAlive(survivors);
        Interlocked.Add(ref threadTotal, GC.GetAllocatedBytesForCurrentThread() - initial);
    })).ToArray();
    foreach (var worker in workers) worker.Start();
    foreach (var worker in workers) worker.Join();
    var busy = RetiredHeapCounter.Capture();
    GC.Collect(2, GCCollectionMode.Forced, blocking: true);
    long quietStart = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 80; i++)
    {
        Thread.Sleep(30);
        for (int j = 0; j < 4096; j++) GC.KeepAlive(new byte[1024]);
    }
    threadTotal += GC.GetAllocatedBytesForCurrentThread() - quietStart;
    var end = RetiredHeapCounter.Capture();
    long raw = end.Raw - start.Raw;
    long restored = end.Evidence!.After.RetiredBytes - start.Evidence!.After.RetiredBytes;
    long corrected = checked(raw + restored);
    bool agrees = threadTotal > 0 && Math.Abs(corrected - threadTotal) <= threadTotal / 100;
    exercised = agrees && Math.Abs(raw - threadTotal) > threadTotal / 100 && restored != 0 &&
        end.Evidence.After.Changes > start.Evidence.After.Changes;
    attempts.Add(new { round, start = start.Evidence, busy = busy.Evidence, end = end.Evidence, startRaw=start.Raw, endRaw=end.Raw,
        threadTotal, raw, restored, corrected, agrees, exercised });
    if (!agrees) break;
}
Console.WriteLine(JsonSerializer.Serialize(new { runtime = Environment.Version.ToString(),
    architecture = RuntimeInformation.ProcessArchitecture.ToString(), attempts, passed = exercised }, JsonSerializerOptions.Web));
return exercised ? 0 : 1;
