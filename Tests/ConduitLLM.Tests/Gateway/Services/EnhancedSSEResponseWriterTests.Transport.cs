using System.IO.Pipelines;
using System.Net;
using System.Text;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace ConduitLLM.Tests.Http.Services;

public partial class EnhancedSSEResponseWriterTests
{
    [Fact]
    public async Task ContentStreamWrite_PreservesBodyOnlyCustomResponse()
    {
        var body = new FramingStream();
        var response = new Mock<HttpResponse>();
        response.SetupGet(r => r.Body).Returns(body);
        response.SetupGet(r => r.Headers).Returns(new HeaderDictionary());
        var writer = response.Object.CreateEnhancedSSEWriter(GatewayJsonOptions.Create());
        await writer.WriteContentEventAsync(new SseReasoningEvent("wrapped"));
        Assert.Equal(2, body.Flushes);
        Assert.Equal(body.Length, writer.BytesWritten);
        Assert.Equal(1, writer.EventsWritten);
    }

    [Fact]
    public async Task ContentStreamWrite_DecoratedBodyIsUsedEvenWhenFeatureProvidesAnotherWriter()
    {
        var ctx = new DefaultHttpContext();
        using var body = new FramingStream();
        var feature = new Mock<IHttpResponseBodyFeature>(MockBehavior.Strict);
        feature.SetupGet(x => x.Stream).Returns(body);
        feature.SetupGet(x => x.Writer).Throws(new NotSupportedException("The wrapper requires Stream"));
        ctx.Features.Set(feature.Object);
        var writer = ctx.Response.CreateEnhancedSSEWriter(GatewayJsonOptions.Create());
        await writer.WriteContentEventAsync(new SseReasoningEvent("wrapped"));
        Assert.Equal(2, body.Flushes);
        Assert.Equal(body.Length, writer.BytesWritten);
        feature.VerifyGet(x => x.Writer, Times.Never());
    }

    [Theory]
    [InlineData("normal")]
    [InlineData("cancelled-flush")]
    [InlineData("completed-reader")]
    [InlineData("cancelled-token")]
    [InlineData("cancelled-flush-error")]
    public async Task ContentPipeWrite_KestrelFlushAndErrorBehavior(string mode)
    {
        var baseline = await ObserveOnKestrel(usePreviousWrite:true, mode);
        var candidate = await ObserveOnKestrel(usePreviousWrite:false, mode);
        Assert.Equal(baseline.Error, candidate.Error);
        Assert.Equal(baseline.EventsWritten, candidate.EventsWritten);
        Assert.Equal(baseline.BytesWritten, candidate.BytesWritten);
        Assert.Equal(baseline.FirstClientFlush, candidate.FirstClientFlush);
        Assert.Equal(baseline.ResponseBytes, candidate.ResponseBytes);
        Assert.True(baseline.PayloadFlushes >= 1);
        Assert.True(candidate.PayloadFlushes >= 1);
        if (mode == "normal")
        {
            Assert.Equal(1, candidate.EventsWritten);
            Assert.Equal(Frame, candidate.ResponseBytes);
            Assert.True(candidate.PayloadFlushes < baseline.PayloadFlushes,
                $"candidate emitted {candidate.PayloadFlushes} transport flushes, original {baseline.PayloadFlushes}");
        }
        else
        {
            Assert.Equal(baseline.PayloadFlushes, candidate.PayloadFlushes);
        }
        Console.WriteLine($"{mode}: baseline/candidate payload flushes {baseline.PayloadFlushes}/{candidate.PayloadFlushes}, "
            + $"event {candidate.EventsWritten}, bytes {candidate.BytesWritten}, error {candidate.Error ?? "none"}");
    }

    private static readonly byte[] Frame = "data: {\"content\":\"probe\"}\n\n"u8.ToArray();
    private sealed record Observation(string? Error, long EventsWritten, long BytesWritten,
        bool FirstClientFlush, int PayloadFlushes, byte[] ResponseBytes);

    private static async Task<Observation> ObserveOnKestrel(bool usePreviousWrite, string mode)
    {
        var outcome = new TaskCompletionSource<Observation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions {EnvironmentName="Testing"});
        using var requestToken = new CancellationTokenSource();
        TracedOutput? transport=null;
        builder.WebHost.ConfigureKestrel(o=>o.Listen(IPAddress.Loopback,0,listener=>listener.Use(next=> async connection =>
        {
            var original=connection.Transport;
            transport=new TracedOutput(original.Output,mode,requestToken);
            connection.Transport=new ObservedPipe(original.Input,transport);
            try { await next(connection); }
            finally { connection.Transport=original; }
        })));
        await using var app=builder.Build();
        app.MapGet("/probe",async (HttpContext ctx)=>
        {
            var writer=ctx.Response.CreateEnhancedSSEWriter(GatewayJsonOptions.Create());
            var serverFeature=ctx.Features.Get<IHttpResponseBodyFeature>()!;
            Assert.Equal(typeof(KestrelServer).Assembly, serverFeature.GetType().Assembly);
            Assert.Equal(typeof(KestrelServer).Assembly, ctx.Response.Body.GetType().Assembly);
            string? error=null;
            try
            {
                if(usePreviousWrite)
                {
                    ctx.Response.ContentType="text/event-stream";
                    ctx.Response.Headers["Cache-Control"]="no-cache, no-transform";
                    ctx.Response.Headers.Append("X-Accel-Buffering","no");
                    await ctx.Response.Body.FlushAsync(requestToken.Token);
                    await ctx.Response.Body.WriteAsync(Frame,requestToken.Token);
                    await ctx.Response.Body.FlushAsync(requestToken.Token);
                }
                else await writer.WriteContentEventAsync(new SseReasoningEvent("probe"),requestToken.Token);
            }
            catch(Exception e) { error=e.GetType().Name; }
            var legacySuccess=error is null;
            outcome.SetResult(new(error,usePreviousWrite?(legacySuccess?1:0):writer.EventsWritten,
                usePreviousWrite?(legacySuccess?Frame.Length:0):writer.BytesWritten,
                usePreviousWrite?legacySuccess:writer.FirstClientFlushAt.HasValue,
                transport!.PayloadFlushes,[]));
        });
        await app.StartAsync();
        try
        {
            string address=Assert.Single(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses);
            using var client=new HttpClient{Timeout=TimeSpan.FromSeconds(10)};
            byte[] bytes;
            try { bytes=await client.GetByteArrayAsync(address+"/probe"); }
            catch(HttpRequestException) when(mode!="normal"){bytes=[];}
            return (await outcome.Task.WaitAsync(TimeSpan.FromSeconds(5))) with {ResponseBytes=bytes};
        }
        finally {await app.StopAsync();}
    }

    // Decorate the actual connection transport instead of replacing the response-body feature.
    private sealed record ObservedPipe(PipeReader Input,PipeWriter Output) : IDuplexPipe;
    private sealed class TracedOutput(PipeWriter inner, string mode, CancellationTokenSource caller) : PipeWriter
    {
        private Memory<byte> _borrowed;
        private bool _sawPayload;
        public int PayloadFlushes {get;private set;}
        public override Memory<byte> GetMemory(int sizeHint=0) => _borrowed=inner.GetMemory(sizeHint);
        public override Span<byte> GetSpan(int sizeHint=0) => GetMemory(sizeHint).Span;
        public override void Advance(int bytes)
        {
            if (_borrowed.Span[..bytes].IndexOf("data: "u8)>=0) _sawPayload=true;
            inner.Advance(bytes);
        }
        public override void CancelPendingFlush()=>inner.CancelPendingFlush();
        public override void Complete(Exception? exception=null)=>inner.Complete(exception);
        public override bool CanGetUnflushedBytes=>inner.CanGetUnflushedBytes;
        public override long UnflushedBytes=>inner.UnflushedBytes;
        public override async ValueTask<FlushResult> FlushAsync(CancellationToken ct=default)
        {
            int n=_sawPayload ? ++PayloadFlushes : 0;
            if(n==2 && mode=="cancelled-flush-error") throw new IOException("probe final flush failed");
            var actual=await inner.FlushAsync(ct);
            if(n!=1)return actual;
            if(mode=="cancelled-token")caller.Cancel();
            return mode switch
            {
                "cancelled-flush" or "cancelled-flush-error" =>new FlushResult(true,false),
                "completed-reader"=>new FlushResult(false,true),
                _=>actual
            };
        }
    }
}