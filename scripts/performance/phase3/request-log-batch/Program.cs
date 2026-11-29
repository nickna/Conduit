using System.Data.Common;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Interceptors;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Gateway.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

sealed record CommandRows(int Rows,Guid? Tx,int BackendPid);
sealed class Observe(NpgsqlDataSource data, QueryMonitoringInterceptor monitor):DbCommandInterceptor
{
    static readonly Regex Insert=new("""INSERT INTO "RequestLogs" \((?<cols>[^)]*)\)\s*VALUES \((?<vals>[^)]*)\)""");
    public readonly List<CommandRows> Commands=[];
    public int RejectRow {get;set;}=0;
    public bool RejectEveryCommand {get;set;}
    public int Injected {get;set;}
    public void Clear(){Commands.Clear();}
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand cmd,CommandEventData evt,InterceptionResult<DbDataReader> result,CancellationToken token=default){
        if(!cmd.CommandText.Contains("INSERT INTO \"RequestLogs\"",StringComparison.Ordinal))return new(result);
        var inserts=Insert.Matches(cmd.CommandText);BatchProof.Check(inserts.Count>0,"Unrecognized EF RequestLog INSERT shape; SQL length="+cmd.CommandText.Length);
        var ctx=evt.Context!;var options=ctx.GetService<IDbContextOptions>().Extensions;
        var np=options.Single(x=>x.Info.IsDatabaseProvider);
        BatchProof.Check(ReferenceEquals(np.GetType().GetProperty("DataSource")!.GetValue(np),data),"Original NpgsqlDataSource lost");
        BatchProof.Check(options.OfType<CoreOptionsExtension>().Single().Interceptors!.Contains(monitor),"Original QueryMonitoringInterceptor lost");
        // A freshly created, different strategy reports nested retries disabled while the real one is executing.
        BatchProof.Check(ExecutionStrategy.Current?.RetriesOnFailure==true,"The active EF execution strategy does not retry");
        int prior=Commands.Sum(x=>x.Rows);
        Commands.Add(new(inserts.Count,ctx.Database.CurrentTransaction?.TransactionId,((NpgsqlConnection)cmd.Connection!).ProcessID));
        if(RejectEveryCommand || RejectRow>prior && RejectRow<=prior+inserts.Count){
            var target=inserts[RejectEveryCommand?0:RejectRow-prior-1];var columns=target.Groups["cols"].Value.Split(',').Select(x=>x.Trim(' ','"')).ToArray();
            int ix=Array.IndexOf(columns,"VirtualKeyId");BatchProof.Check(ix>=0,"VirtualKeyId parameter was not found");
            var key=target.Groups["vals"].Value.Split(',')[ix].Trim().TrimStart('@');cmd.Parameters[key].Value=int.MaxValue;Injected++;
        }
        return new(result);
    }
}
sealed class Commits:DbTransactionInterceptor
{
    public readonly List<Guid> Ids=[];
    public override Task TransactionCommittedAsync(DbTransaction tx,TransactionEndEventData evt,CancellationToken token=default){Ids.Add(evt.TransactionId);return Task.CompletedTask;}
}

class BatchProof
{
    sealed class Errors:Microsoft.Extensions.Logging.ILoggerProvider,Microsoft.Extensions.Logging.ILogger
    {
        public void Dispose(){} public Microsoft.Extensions.Logging.ILogger CreateLogger(string category)=>this;
        public IDisposable? BeginScope<TState>(TState state) where TState:notnull=>null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level)=>level>=Microsoft.Extensions.Logging.LogLevel.Error;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level,Microsoft.Extensions.Logging.EventId id,TState state,Exception? error,Func<TState,Exception?,string> format){
            if(error!=null)Console.Error.WriteLine("Persistence prerequisite exception: "+error.GetBaseException().GetType().Name+" "+error.GetBaseException().Message.Split('\n')[0]);
        }
    }
    static readonly PropertyInfo[] Props=typeof(RequestLog).GetProperties().Where(p=>p.CanRead&&p.CanWrite&&p.Name is not (nameof(RequestLog.Id) or nameof(RequestLog.VirtualKey))).ToArray();
    public static void Check(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
    static RequestLog Copy(RequestLog source){var target=new RequestLog();foreach(var p in Props)p.SetValue(target,p.GetValue(source));return target;}
    static async Task<long> Count(NpgsqlDataSource data){await using var c=data.CreateCommand("SELECT count(*) FROM \"RequestLogs\"");return Convert.ToInt64(await c.ExecuteScalarAsync());}
    public static async Task Main(string[] args){
        string arm=args[0],url=Environment.GetEnvironmentVariable("PROOF_DB")!,outFile=args[1];bool candidate=arm=="candidate";
        await using var ds=NpgsqlDataSource.Create(url);var monitor=new QueryMonitoringInterceptor(NullLogger<QueryMonitoringInterceptor>.Instance,Options.Create(new QueryMonitoringOptions()));
        var obs=new Observe(ds,monitor);var commits=new Commits();var svcs=new ServiceCollection();svcs.AddLogging();svcs.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(new Errors());
        svcs.AddDbContextFactory<ConduitDbContext>(b=>b.UseNpgsql(ds,o=>o.EnableRetryOnFailure(5,TimeSpan.FromSeconds(10),null)).AddInterceptors(monitor,obs,commits));svcs.AddAuditServices();
        await using var provider=svcs.BuildServiceProvider();var service=(RequestLogService)provider.GetRequiredService<IRequestLogRuntimeWriter>();
        Check(candidate==(service.GetType().Name=="GatewayRequestLogService"),"Published Gateway registration does not match arm");
        var factory=provider.GetRequiredService<IDbContextFactory<ConduitDbContext>>();RequestLog[] seeds;
        if(args.Length>2 && args[2]=="options-only"){
            await using var db=await factory.CreateDbContextAsync();var strategy=db.Database.CreateExecutionStrategy();Check(strategy.RetriesOnFailure,"Missing outer retry strategy");
            await strategy.ExecuteAsync(()=>{Check(ExecutionStrategy.Current?.RetriesOnFailure==true && !db.Database.CreateExecutionStrategy().RetriesOnFailure,"Nested EF retry semantics differ");return Task.CompletedTask;});
            Console.WriteLine("Verified actual current EF retry strategy and nested behavior without opening PostgreSQL.");return;
        }
        await using(var db=await factory.CreateDbContextAsync()){
            seeds=await db.RequestLogs.AsNoTracking().Where(r=>r.RequestPath=="/v1/responses" && r.StatusCode==200 && r.Cost>0 && r.BilledAtUtc!=null).OrderBy(r=>r.Id).Take(1300).ToArrayAsync();
        }
        Check(seeds.Length==1300,"Funded donor missing verified rows");
        long initial=await Count(ds);var expected=new List<(int id,int template)>();var operations=new List<object>();
        await service.StartAsync(default);
        void Shape(int n,bool shouldCommit){
            var shape=obs.Commands.ToArray();Check(shape.Sum(c=>c.Rows)==n,$"Wrong EF batch row count for {arm}, expected {n}, saw [{string.Join(',',shape.Select(c=>c.Rows))}]");
            if(candidate){var parts=Enumerable.Range(0,(n+24)/25).Select(i=>Math.Min(25,n-i*25));Check(shape.Select(c=>c.Rows).SequenceEqual(parts),"Expected request-log-only max batch size 25");
                var tx=shape[0].Tx;Check(tx.HasValue && shape.All(x=>x.Tx==tx) && commits.Ids.Count(x=>x==tx.Value)==(shouldCommit?1:0),"Commands did not share expected single transaction outcome");}
        }
        void VerifyIds(RequestLog[] rows,RequestLog[] origins){Check(rows.All(x=>x.Id>0),"Generated ID was not propagated");expected.AddRange(rows.Zip(origins,(x,y)=>(x.Id,y.Id)));}
        for(int batch=0;batch<12;batch++){
            var origins=seeds.Skip(batch*100).Take(100).ToArray();var pending=origins.Select(Copy).ToArray();obs.Clear();var start=Stopwatch.GetTimestamp();
            foreach(var r in pending)await service.LogEventAsync(r);await service.FlushEventsAsync();var ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Shape(100,true);VerifyIds(pending,origins);operations.Add(new{stage="normal",batch,ms,commands=obs.Commands.ToArray()});
        }
        var retryOrigins=seeds[..100];var retry=retryOrigins.Select(Copy).ToArray();obs.Clear();obs.RejectRow=76;long pre=await Count(ds);
        foreach(var r in retry)await service.LogEventAsync(r);
        Check(obs.Injected==1 && await Count(ds)==pre && retry.All(r=>r.Id==0),"FK rejection did not roll back the entire flush");Shape(100,false);operations.Add(new{stage="fk-failure",commands=obs.Commands.ToArray()});
        obs.RejectRow=0;obs.Clear();await service.FlushEventsAsync();Shape(100,true);VerifyIds(retry,retryOrigins);Check(await Count(ds)==pre+100,"Retry duplicated or lost rows");
        var finalOrigins=seeds[..127];var final=finalOrigins.Select(Copy).ToArray();obs.RejectEveryCommand=true;long beforeStop=await Count(ds);
        foreach(var r in final)await service.LogEventAsync(r);
        Check(await Count(ds)==beforeStop && final.All(r=>r.Id==0),"Rejected threshold attempts leaked rows");
        try{await service.StopAsync(new CancellationToken(true));throw new Exception("Expected cancellation");}catch(OperationCanceledException){}
        obs.RejectEveryCommand=false;obs.Clear();await service.StopAsync(default);Shape(127,true);VerifyIds(final,finalOrigins);operations.Add(new{stage="shutdown-127",commands=obs.Commands.ToArray()});
        Check(await Count(ds)==initial+expected.Count && expected.Select(x=>x.id).Distinct().Count()==expected.Count,"Final row conservation failed");
        await using var verify=ds.CreateCommand("""
            SELECT count(*), count(*) FILTER (WHERE to_jsonb(a)-'Id'=to_jsonb(b)-'Id') FROM unnest(@ids,@seeds) u(i,s)
            JOIN "RequestLogs" a ON a."Id"=u.i JOIN "RequestLogs" b ON b."Id"=u.s
            """);verify.Parameters.AddWithValue("ids",expected.Select(x=>x.id).ToArray());verify.Parameters.AddWithValue("seeds",expected.Select(x=>x.template).ToArray());
        await using var result=await verify.ExecuteReaderAsync();Check(await result.ReadAsync() && result.GetInt64(0)==expected.Count && result.GetInt64(1)==expected.Count,"Relational row, billing, JSON or returned ID differed");
        File.WriteAllText(outFile,JsonSerializer.Serialize(new{arm,service=service.GetType().FullName,initial,matchedAllFields=expected.Count,foreignKeyRejected=true,exactlyOnceRetry=true,shutdownRows=127,usedOriginalDataSourceInterceptorsAndRetry=true,operations},new JsonSerializerOptions{TypeInfoResolver=new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()}));
    }
}
