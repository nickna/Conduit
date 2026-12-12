using ConduitLLM.Persistence;

namespace ConduitLLM.Tests.Persistence;

public sealed class VirtualKeyFunctionAccessTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1,,2")]
    [InlineData("1,invalid,2")]
    [InlineData("0")]
    [InlineData("-1")]
    public void Allows_MissingOrMalformedEntitlementFailsClosed(string? storedValue)
    {
        var key = Key(storedValue);

        Assert.False(VirtualKeyFunctionAccess.Allows(key, 1, DateTime.UtcNow));
    }

    [Fact]
    public void Allows_OnlyExplicitConfigurationIsAccepted()
    {
        var key = Key("3,7");

        Assert.True(VirtualKeyFunctionAccess.Allows(key, 7, DateTime.UtcNow));
        Assert.False(VirtualKeyFunctionAccess.Allows(key, 8, DateTime.UtcNow));
    }

    private static VirtualKeyRuntimeRecord Key(string? allowedIds) => new()
    {
        Id = 1,
        KeyName = "fixture",
        KeyHash = "hash",
        IsEnabled = true,
        AllowedFunctionConfigurationIds = allowedIds,
        Group = new VirtualKeyGroupRuntimeRecord { Id = 1, GroupName = "fixture" }
    };
}
