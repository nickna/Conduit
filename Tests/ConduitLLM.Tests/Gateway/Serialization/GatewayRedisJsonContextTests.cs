using System.Text.Json;
using ConduitLLM.Gateway.Serialization;

namespace ConduitLLM.Tests.Gateway.Serialization;

public sealed class GatewayRedisJsonContextTests
{
    [Theory]
    [InlineData("""{"Id":7,"CostName":"video","ParsedPricingConfiguration":{"Rates":{"720p_5":0.25}}}""")]
    [InlineData("""{"id":7,"modelProviderMappings":[{"id":42}]}""")]
    public void LegacyCostInvalidationOnlyRequiresTheTopLevelId(string payload)
    {
        var value = JsonSerializer.Deserialize(payload, GatewayRedisJsonContext.Default.LegacyModelCost);

        Assert.NotNull(value);
        Assert.Equal(7, value.Id);
    }

    [Fact]
    public void LegacyCostInvalidationRejectsEntriesWithoutAnId()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """{"PricingConfiguration":{"Id":42}}""",
            GatewayRedisJsonContext.Default.LegacyModelCost));
    }
}
