using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

public static class StartupHook
{
    public static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("CONDUIT_REQUESTLOG_FLUSH") is { Length: > 0 } path)
            new FlushObserver(path).Start();
    }
}

internal sealed class FlushObserver(string path) : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
{
    private const string Hosting = "Microsoft.AspNetCore.Hosting.HttpRequestIn";
    private const string Save = "Microsoft.EntityFrameworkCore.Update.SaveChanges";
    private const string Command = "Microsoft.EntityFrameworkCore.Database.Command.Command";
    private readonly ConcurrentDictionary<ActivityTraceId, string> traces = new();
    private readonly ConcurrentDictionary<ActivityTraceId, bool> live = new();
    private readonly ConcurrentDictionary<Guid, SaveOperation> pending = new();
    private readonly ConcurrentDictionary<Guid, Insert> running = new();
    private readonly ConcurrentQueue<SaveOperation> saves = new();
    private readonly ConcurrentQueue<Insert> inserts = new();
    private int started, completed, errors;
    private sealed record Owner(string Id, bool Active);
    private sealed record SaveOperation(int Id, Guid Context, long Start, Owner Caller)
    {
        public long End;
        public Owner? FinishedBy;
        public int Count;
        public string Result = "";
        public int HasRequestLogs;
    }
    private readonly ConcurrentDictionary<Guid, bool> committed = new();
    private sealed record Insert(Guid Id, SaveOperation Parent, long Start, Owner Caller, int? Backend, int Statements,Guid? Transaction)
    {
        public long End;
        public Owner? FinishedBy;
        public string Result = "";
    }
    private Owner Current() => Activity.Current is {} a && traces.TryGetValue(a.TraceId, out var id)
        ? new(id, live.ContainsKey(a.TraceId)) : new("-", false);
    public void Start()
    {
        DiagnosticListener.AllListeners.Subscribe(this);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            using var file = new StreamWriter(new FileStream(path, FileMode.CreateNew));
            file.WriteLine($"v1\t{Environment.ProcessId}\t{Stopwatch.Frequency}\t{traces.Count}\t{live.Count}\t{started}\t{completed}\t{pending.Count}\t{running.Count}\t{errors}");
            foreach (var s in saves.Where(s => s.HasRequestLogs > 0))
                file.WriteLine($"save\t{s.Id}\t{s.Context}\t{s.Start}\t{s.End}\t{s.Caller.Id}\t{s.Caller.Active}\t{s.FinishedBy?.Id}\t{s.FinishedBy?.Active}\t{s.Count}\t{s.Result}");
            foreach (var q in inserts)
                file.WriteLine($"insert\t{q.Parent.Id}\t{q.Id}\t{q.Start}\t{q.End}\t{q.Caller.Id}\t{q.Caller.Active}\t{q.FinishedBy?.Id}\t{q.FinishedBy?.Active}\t{q.Backend}\t{q.Statements}\t{q.Result}\t{q.Transaction}\t{q.Transaction.HasValue && committed.ContainsKey(q.Transaction.Value)}");
        };
    }
    public void OnNext(DiagnosticListener listener)
    {
        if (listener.Name == "Microsoft.AspNetCore")
            listener.Subscribe(this, (string k) => k is Hosting + ".Start" or Hosting + ".Stop");
        if (listener.Name == "Microsoft.EntityFrameworkCore")
            listener.Subscribe(this, (string k) => k is Save + "Starting" or Save + "Completed" or Save + "Failed" or Save + "Canceled" or "Microsoft.EntityFrameworkCore.Database.Transaction.TransactionCommitted"
                || (!pending.IsEmpty && (k is Command + "Executing" or Command + "Executed" or Command + "Error" or Command + "Canceled")));
    }
    public void OnNext(KeyValuePair<string, object?> e)
    {
        var tick = Stopwatch.GetTimestamp();
        try
        {
            if (e.Key == Hosting + ".Start" && Activity.Current is {} a && e.Value is HttpContext h
                && h.Request.Headers.TryGetValue("X-Phase0-Case-Id", out var header))
            {
                var id = header.ToString();
                if (!id.StartsWith("core-r", StringComparison.Ordinal) || !id.Contains("-responses-json-m", StringComparison.Ordinal)) return;
                if (!traces.TryAdd(a.TraceId, id) || !live.TryAdd(a.TraceId, true)) Interlocked.Increment(ref errors);
            }
            else if (e.Key == Hosting + ".Stop" && Activity.Current is {} done) live.TryRemove(done.TraceId, out _);
            else if (e.Key=="Microsoft.EntityFrameworkCore.Database.Transaction.TransactionCommitted" && e.Value is TransactionEndEventData tx) committed.TryAdd(tx.TransactionId,true);
            else if (e.Key == Save + "Starting" && e.Value is DbContextEventData { Context: {} db })
            {
                var row = new SaveOperation(Interlocked.Increment(ref started), db.ContextId.InstanceId, tick, Current());
                if (!pending.TryAdd(row.Context, row)) Interlocked.Increment(ref errors);
                saves.Enqueue(row);
            }
            else if (e.Key.StartsWith(Save, StringComparison.Ordinal) && e.Value is DbContextEventData { Context: {} ctx })
            {
                if (!pending.TryRemove(ctx.ContextId.InstanceId, out var row)) { Interlocked.Increment(ref errors); return; }
                row.End = tick;
                row.FinishedBy = Current();
                row.Result = e.Key[Save.Length..];
                row.Count = e.Value is SaveChangesCompletedEventData ce ? ce.EntitiesSavedCount : -1;
                Interlocked.Increment(ref completed);
            }
            else if (e.Key == Command + "Executing" && e.Value is CommandEventData { Context: {} context } cmd
                && pending.TryGetValue(context.ContextId.InstanceId, out var save))
            {
                var sql = cmd.Command.CommandText.AsSpan();
                const string target = "INSERT INTO \"RequestLogs\"";
                var count = sql.Count(target.AsSpan());
                if (count == 0) return;
                int? pid = (cmd.Command.Connection as NpgsqlConnection)?.ProcessID;
                var q = new Insert(cmd.CommandId, save, tick, Current(), pid, count,context.Database.CurrentTransaction?.TransactionId);
                if (!running.TryAdd(q.Id, q)) Interlocked.Increment(ref errors);
                Interlocked.Increment(ref save.HasRequestLogs);
                inserts.Enqueue(q);
            }
            else if (e.Value is CommandEndEventData end && running.TryRemove(end.CommandId, out var q))
            {
                q.End = tick;
                q.FinishedBy = Current();
                q.Result = e.Key[Command.Length..];
            }
        }
        catch (Exception) { Interlocked.Increment(ref errors); }
    }
    public void OnError(Exception e) => Interlocked.Increment(ref errors);
    public void OnCompleted() { }
}
