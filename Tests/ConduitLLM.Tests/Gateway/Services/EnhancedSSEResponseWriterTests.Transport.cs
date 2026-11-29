using System.IO.Pipelines;
using System.Net;
using System.Text;
using ConduitLLM.Core.Middleware;
using ConduitLLM.Gateway.Middleware;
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
using Microsoft.Extensions.Logging;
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
    [InlineData(false)]
    [InlineData(true)]
    public async Task CountedCustomStream_ReportsSuccessfulWriteBeforeFinalFlush(bool failFinalFlush)
    {
        var ctx = new DefaultHttpContext();
        using var body = new FramingStream { FailEventFlush = failFinalFlush };
        var originalFeature = new Mock<IHttpResponseBodyFeature>(MockBehavior.Strict);
        originalFeature.SetupGet(x => x.Stream).Returns(body);
        ctx.Features.Set(originalFeature.Object);
        using var counted = new CountingStream(body);
        ctx.Response.Body = counted;
        var writer = ctx.Response.CreateEnhancedSSEWriter(GatewayJsonOptions.Create());
        Task write = writer.WriteContentEventAsync(new SseReasoningEvent("probe"));
        if (failFinalFlush) await Assert.ThrowsAsync<IOException>(() => write);
        else await write;
        Assert.Equal(2, body.Flushes);
        Assert.Equal(Frame, body.ToArray());
        Assert.Equal(Frame.Length, counted.BytesWritten);
        Assert.Equal(failFinalFlush ? 0 : 1, writer.EventsWritten);
        Assert.Equal(failFinalFlush ? 0 : Frame.Length, writer.BytesWritten);
        originalFeature.VerifyGet(x => x.Writer, Times.Never());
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
        Assert.Equal(baseline.HttpMetricBytes, candidate.HttpMetricBytes);
        Assert.Equal(baseline.FirstClientFlush, candidate.FirstClientFlush);
        Assert.Equal(baseline.ResponseBytes, candidate.ResponseBytes);
        Assert.True(baseline.PayloadFlushes >= 1);
        Assert.True(candidate.PayloadFlushes >= 1);
        if (mode == "normal")
        {
            Assert.Equal(1, candidate.EventsWritten);
            Assert.Equal(Frame, candidate.ResponseBytes);
            Assert.Equal(Frame.Length, candidate.HttpMetricBytes);
            Assert.True(candidate.PayloadFlushes < baseline.PayloadFlushes,
                $"candidate emitted {candidate.PayloadFlushes} transport flushes, original {baseline.PayloadFlushes}");
        }
        else
        {
            Assert.Equal(baseline.PayloadFlushes, candidate.PayloadFlushes);
        }
        if (mode == "cancelled-token")
        {
            Assert.Equal(0, candidate.EventsWritten);
            Assert.Equal(Frame.Length, candidate.HttpMetricBytes);
        }
        Console.WriteLine($"{mode}: baseline/candidate payload flushes {baseline.PayloadFlushes}/{candidate.PayloadFlushes}, "
            + $"event {candidate.EventsWritten}, SSE bytes {candidate.BytesWritten}, HTTP metric bytes {candidate.HttpMetricBytes}, error {candidate.Error ?? "none"}");
    }

    private static readonly byte[] Frame = "data: {\"content\":\"probe\"}\n\n"u8.ToArray();
    private sealed record Observation(string? Error, long EventsWritten, long BytesWritten,
        bool FirstClientFlush, int PayloadFlushes, byte[] ResponseBytes, long HttpMetricBytes = 0);

    private sealed class ObservedGatewayMetrics(RequestDelegate next, ILogger<HttpMetricsMiddleware> logger,
        TaskCompletionSource<long> reported) : HttpMetricsMiddleware(next, logger)
    {
        protected override void RecordResponseMetrics(string method, string path, int statusCode,
            double durationSeconds, long responseBytes, HttpContext context)
        {
            base.RecordResponseMetrics(method, path, statusCode, durationSeconds, responseBytes, context);
            reported.TrySetResult(responseBytes);
        }
    }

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
        var reported = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Use(next => new ObservedGatewayMetrics(next,
            app.Services.GetRequiredService<ILogger<HttpMetricsMiddleware>>(), reported).InvokeAsync);
        const string path = "/v1/chat/completions";
        app.MapGet(path,async (HttpContext ctx)=>
        {
            var writer=ctx.Response.CreateEnhancedSSEWriter(GatewayJsonOptions.Create());
            var serverFeature=ctx.Features.Get<IHttpResponseBodyFeature>()!;
            var responseFeature = Assert.IsType<StreamResponseBodyFeature>(serverFeature);
            Assert.IsType<CountingStream>(ctx.Response.Body);
            Assert.Same(ctx.Response.Body, responseFeature.Stream);
            Assert.NotNull(responseFeature.PriorFeature);
            Assert.Equal(typeof(KestrelServer).Assembly, responseFeature.PriorFeature.GetType().Assembly);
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
            try { bytes=await client.GetByteArrayAsync(address+path); }
            catch(HttpRequestException) when(mode!="normal"){bytes=[];}
            return (await outcome.Task.WaitAsync(TimeSpan.FromSeconds(5))) with {
                ResponseBytes=bytes, HttpMetricBytes=await reported.Task.WaitAsync(TimeSpan.FromSeconds(5)) };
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
