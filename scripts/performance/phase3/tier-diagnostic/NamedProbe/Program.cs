using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Text.Json;
using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;

static Anchor Clock()
{
    long lo = Stopwatch.GetTimestamp();
    long utc = DateTime.UtcNow.Ticks;
    return new(lo, Stopwatch.GetTimestamp(), utc);
}

if (args[0] == "capture")
{
    int pid = int.Parse(args[1]);
    var provider = new EventPipeProvider("Microsoft-Windows-DotNETRuntime", EventLevel.Verbose,
        (long)(ClrTraceEventParser.Keywords.Jit | ClrTraceEventParser.Keywords.Loader));
    var before = Clock();
    using var session = new DiagnosticsClient(pid).StartEventPipeSession(new[] { provider }, requestRundown: true, circularBufferMB: 128);
    await using var stream = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write);
    var writer = session.EventStream.CopyToAsync(stream);
    var ready = Clock();
    File.WriteAllText(args[3], pid.ToString());
    var elapsed = Stopwatch.StartNew();
    while (!File.Exists(args[4]) && !writer.IsCompleted && elapsed.Elapsed.TotalSeconds < 300)
        await Task.Delay(50);
    if (!File.Exists(args[4]) || writer.IsCompleted) throw new InvalidDataException("Lost method session before observer release");
    var stop = Clock();
    session.Stop();
    await writer;
    var finished = Clock();
    File.WriteAllText(args[5], JsonSerializer.Serialize(new ClockRecord(pid, Stopwatch.Frequency, before, ready, stop, finished)));
    return;
}

if (args[0] != "decode") throw new ArgumentException("Expected capture or decode");
var clock = JsonSerializer.Deserialize<ClockRecord>(File.ReadAllBytes(args[2]))!;
using var events = new EventPipeEventSource(args[1]);
var modules = new Dictionary<long, string>();
var pending = new Dictionary<(int, long), Stack<Start>>();
var records = new List<Span>();
int unmatchedLoads = 0;
double maxClockErrorMs = 0;
void Module(ModuleLoadUnloadTraceData e)
{
    if (!string.IsNullOrWhiteSpace(e.ModuleILPath))
        modules[e.ModuleID] = e.ModuleILPath;
}
events.Clr.LoaderModuleLoad += Module;
events.Clr.LoaderModuleDCStartV2 += Module;
events.Clr.LoaderModuleDCStopV2 += Module;
var rundown = new ClrRundownTraceEventParser(events);
rundown.LoaderModuleDCStop += Module;
rundown.LoaderModuleDCStart += Module;
void CheckClock(TraceEvent e)
{
    if (e.ProcessID != clock.pid || e.TimeStampQPC < clock.before.lo || e.TimeStampQPC > clock.finished.hi)
        throw new InvalidDataException($"Foreign process or QPC timestamp in named trace: {e.ProcessID}, {e.TimeStampQPC}");
    double clockElapsed = (e.TimeStampQPC - clock.before.lo) / (double)clock.frequency;
    double utcElapsed = (e.TimeStamp.ToUniversalTime().Ticks - clock.before.utcTicks) / (double)TimeSpan.TicksPerSecond;
    maxClockErrorMs = Math.Max(maxClockErrorMs, 1000 * Math.Abs(clockElapsed - utcElapsed));
}
events.Clr.MethodJittingStarted += e =>
{
    CheckClock(e);
    var key = (e.ThreadID, e.MethodID);
    if (!pending.TryGetValue(key, out var starts)) pending.Add(key, starts = new());
    starts.Push(new(e.TimeStampQPC, e.ModuleID, e.MethodToken, e.MethodILSize, e.MethodNamespace, e.MethodName, e.MethodSignature));
};
events.Clr.MethodLoadVerbose += e =>
{
    if (!e.IsJitted) return;
    CheckClock(e);
    if (!pending.TryGetValue((e.ThreadID,e.MethodID), out var starts) || !starts.TryPop(out var start))
    {
        unmatchedLoads++;
        return;
    }
    if (e.TimeStampQPC < start.begin || e.ModuleID != start.moduleId)
        throw new InvalidDataException("Nonmatching CLR JIT method span");
    records.Add(new(e.ThreadID, start.begin, e.TimeStampQPC, e.MethodID, start.moduleId, start.token, start.ilBytes,
                    start.declaringType, start.method, start.signature, e.OptimizationTier.ToString()));
};
events.Process();
if (events.EventsLost != 0 || records.Count == 0 || maxClockErrorMs > 5)
    throw new InvalidDataException($"Invalid CLR capture: {events.EventsLost} lost, {records.Count} spans, {maxClockErrorMs:F3} ms maximum clock error");
File.WriteAllText(args[3], JsonSerializer.Serialize(new {
    clock, events.EventsLost, maxClockErrorMs, unmatchedLoads, unmatchedStarts=pending.Values.Sum(s=>s.Count), modules, records
}));

record Anchor(long lo,long hi,long utcTicks);
record ClockRecord(int pid,long frequency,Anchor before,Anchor ready,Anchor stop,Anchor finished);
record Start(long begin,long moduleId,int token,int ilBytes,string declaringType,string method,string signature);
record Span(int tid,long begin,long end,long methodId,long moduleId,int token,int ilBytes,string declaringType,string method,string signature,string tier);
