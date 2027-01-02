using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.Tests.TestHelpers;

internal static class IpFilterLogAssertions
{
    public static void AssertIpFilterDenial<T>(this Mock<ILogger<T>> logger,
        string expectedMessage, string matchedRule, string marker)
    {
        var entries = logger.Invocations
            .Where(call => call.Method.Name == nameof(ILogger.Log))
            .Select(call => (Level: (LogLevel)call.Arguments[0], State: call.Arguments[2]))
            .ToList();

        var warning = Assert.Single(entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(expectedMessage, warning.State.ToString());
        var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(warning.State)
            .ToDictionary(field => field.Key, field => field.Value);
        Assert.Equal("deny-rule", fields["ReasonCode"]);
        Assert.Equal(matchedRule, fields["MatchedRule"]);
        Assert.DoesNotContain("Reason", fields.Keys);

        // A sink can record structured values independently of the rendered message.
        Assert.All(entries, entry =>
        {
            Assert.DoesNotContain(marker, entry.State.ToString());
            if (entry.State is IEnumerable<KeyValuePair<string, object?>> values)
            {
                Assert.DoesNotContain(values, field => field.Value?.ToString()?.Contains(marker) == true);
            }
        });
    }
}
