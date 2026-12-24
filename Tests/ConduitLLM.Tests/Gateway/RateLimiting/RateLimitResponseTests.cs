using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.RateLimiting;

using Microsoft.AspNetCore.Http;

namespace ConduitLLM.Tests.Gateway.RateLimiting;

[Trait("Category", "Unit")]
[Trait("Component", "ModelRateLimits")]
public class RateLimitResponseTests
{
    [Theory]
    [InlineData("model:Provider/GPT-5 + 10%:rpm", "model:Provider/GPT-5 + 10%:rpm")]
    [InlineData("model:Provider/Straße:tpm", "model:Provider/Stra%C3%9Fe:tpm")]
    [InlineData("model:a\r\n\t\u007Fb:rpm", "model:a%0D%0A%09%7Fb:rpm")]
    public void SetHeaders_ModelScope_EncodesOnlyUnsafeHeaderBytes(string scope, string expectedHeader)
    {
        var context = new DefaultHttpContext();
        var reset = DateTime.UtcNow.AddMinutes(1);
        RateLimitResponse.SetHeaders(context, 5, 0, reset, scope);
        var result = RateLimitResponse.AsResult(context, scope, 5, reset);

        Assert.Equal(expectedHeader, context.Response.Headers["X-RateLimit-Scope"].ToString());
        var body = Assert.IsType<OpenAIErrorResponse>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.StartsWith(scope, body.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DegradedResult_UnicodeScope_UsesSameSafeHeaderAsMiddleware()
    {
        const string scope = "model:Straße:rpm";
        const string expected = "model:Stra%C3%9Fe:rpm";
        var filter = new DefaultHttpContext();
        var middleware = new DefaultHttpContext();

        RateLimitResponse.DegradedResult(filter, scope);
        await RateLimitResponse.WriteDegradedAsync(middleware, scope);

        Assert.Equal(expected, filter.Response.Headers["X-RateLimit-Scope"].ToString());
        Assert.Equal(expected, middleware.Response.Headers["X-RateLimit-Scope"].ToString());
    }
}
