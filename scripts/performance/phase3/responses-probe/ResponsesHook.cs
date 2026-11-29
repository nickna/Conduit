using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

public static class StartupHook
{
    public static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("CONDUIT_RESPONSES_TIMING") is {Length:>0} path)
            new ResponsesTiming(path).Start();
    }
}

internal sealed class ResponsesTiming(string destination) : IObserver<DiagnosticListener>,IObserver<KeyValuePair<string,object?>>
{
    private const string Hosting="Microsoft.AspNetCore.Hosting.HttpRequestIn";
    private const string Mark="Conduit.Qualification.ResponsesTiming";
    private readonly ConcurrentDictionary<ActivityTraceId,Request> active=new();
    private readonly ConcurrentQueue<Finished> finished=new();
    private readonly ConcurrentQueue<Segment> stages=new();
    private int errors;
    private readonly record struct Anchor(long Before,long UtcTicks,long After)
    {
        public static Anchor Capture() {
            var before=Stopwatch.GetTimestamp();var utc=DateTime.UtcNow.Ticks;return new(before,utc,Stopwatch.GetTimestamp());
        }
    }
    private sealed record Request(string Id,HttpContext Context,long Start,Anchor Clock);
    private sealed record Finished(string Id,string AuditKey,long Start,Anchor StartClock,long End,Anchor EndClock,long AuthenticatedUtcTicks,long BilledUtcTicks);
    private sealed record Began(string Id,string Kind,long Start);
    private sealed record Segment(string Id,string Kind,long Start,long End);
    private static bool Target(string id) {
        const string middle="-responses-json-m";
        if(!id.StartsWith("core-r",StringComparison.Ordinal))return false;
        var pos=id.IndexOf(middle,6,StringComparison.Ordinal);
        var rep=pos<7?ReadOnlySpan<char>.Empty:id.AsSpan(6,pos-6);
        if(rep.IsEmpty || rep[0]=='0' || rep.ContainsAnyExceptInRange('0','9'))return false;
        var suffix=id.AsSpan(pos+middle.Length);
        return suffix.Length==4 && suffix[0]=='0' && !suffix.ContainsAnyExceptInRange('0','9');
    }
    private static string? Kind(string source,string name)=> (source,name) switch {
        ("ConduitLLM.Gateway.Requests","gateway.auth.validate")=>"auth",
        ("ConduitLLM.Gateway.Requests","gateway.usage.tracking")=>"usage",
        ("System.Net.Http","System.Net.Http.HttpRequestOut")=>"upstream",
        _=>null
    };

    public void Start() {
        DiagnosticListener.AllListeners.Subscribe(this);
        ActivitySource.AddActivityListener(new ActivityListener {
            ShouldListenTo=s=>s.Name is "Microsoft.AspNetCore" or "ConduitLLM.Gateway.Requests" or "System.Net.Http",
            Sample=(ref ActivityCreationOptions<ActivityContext> o)=>o.Source.Name=="Microsoft.AspNetCore"
                || (Kind(o.Source.Name,o.Name)!=null && active.ContainsKey(o.TraceId))
                    ? ActivitySamplingResult.PropagationData : ActivitySamplingResult.None,
            ActivityStarted=a=>{
                var kind=Kind(a.Source.Name,a.OperationName);
                if(kind!=null && active.TryGetValue(a.TraceId,out var request))a.SetCustomProperty(Mark,new Began(request.Id,kind,Stopwatch.GetTimestamp()));
            },
            ActivityStopped=a=>{
                var end=Stopwatch.GetTimestamp();
                if(a.GetCustomProperty(Mark) is Began b)stages.Enqueue(new Segment(b.Id,b.Kind,b.Start,end));
            }
        });
        AppDomain.CurrentDomain.ProcessExit+=(_,_)=>{
            using var file=new StreamWriter(new FileStream(destination,FileMode.CreateNew));
            file.WriteLine($"v2\t{Environment.ProcessId}\t{Stopwatch.Frequency}\t{active.Count}\t{errors}");
            foreach(var r in finished) {
                var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(r.AuditKey)));
                file.WriteLine($"request\t{r.Id}\t{key}\t{r.Start}\t{r.StartClock.Before}\t{r.StartClock.UtcTicks}\t{r.StartClock.After}\t{r.End}\t{r.EndClock.Before}\t{r.EndClock.UtcTicks}\t{r.EndClock.After}\t{r.AuthenticatedUtcTicks}\t{r.BilledUtcTicks}");
            }
            foreach(var s in stages)file.WriteLine($"{s.Kind}\t{s.Id}\t{s.Start}\t{s.End}");
        };
    }
    public void OnNext(DiagnosticListener source) {
        if(source.Name=="Microsoft.AspNetCore")source.Subscribe(this,(string e)=>e is Hosting+".Start" or Hosting+".Stop");
    }
    public void OnNext(KeyValuePair<string,object?> e) {
        if(Activity.Current is not {} a)return;
        if(e.Key==Hosting+".Start" && e.Value is HttpContext ctx && ctx.Request.Headers.TryGetValue("X-Phase0-Case-Id",out var header)) {
            var id=header.ToString();
            if(Target(id) && !active.TryAdd(a.TraceId,new Request(id,ctx,Stopwatch.GetTimestamp(),Anchor.Capture())))Interlocked.Increment(ref errors);
        } else if(e.Key==Hosting+".Stop" && active.TryRemove(a.TraceId,out var r)){
            var end=Stopwatch.GetTimestamp();var clock=Anchor.Capture();
            static long ExistingUtc(HttpContext context,string key) =>
                context.Items.TryGetValue(key,out var value) && value is DateTime stamp && stamp.Kind==DateTimeKind.Utc ? stamp.Ticks : 0;
            finished.Enqueue(new Finished(r.Id,r.Context.TraceIdentifier,r.Start,r.Clock,end,clock,
                ExistingUtc(r.Context,"RequestStartTime"),ExistingUtc(r.Context,"Conduit.BillingOccurredAtUtc")));
        }
    }
    public void OnError(Exception e)=>Interlocked.Increment(ref errors);
    public void OnCompleted(){}
}
