using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services.Batches;

using Microsoft.Extensions.Options;

namespace ConduitLLM.SerializationTests;

public sealed class BatchWireTests
{
    [Fact]
    public async Task RewrittenToolAndExtensionContractsWorkWithoutReflection()
    {
        Assert.False(JsonSerializer.IsReflectionEnabledByDefault);
        const string row = """
            {"custom_id":"one","method":"POST","url":"/v1/chat/completions","body":{"model":"alias","messages":[{"role":"user","content":"Find it"}],"tools":[{"type":"function","function":{"name":"lookup","parameters":{"type":"object","properties":{"q":{"type":"string"}}}}}],"metadata":{"tag":"value"},"max_completion_tokens":32}}
            """;
        var processor = new BatchJsonlProcessor(Options.Create(new BillingAdmissionOptions()), Options.Create(new BatchFileOptions()));
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(row));
        using var output = new MemoryStream();
        var summary = await processor.RewriteAsync(input, output, 4096,
            new(ProviderType.OpenAI, "alias", "gpt-4.1-mini", true), default);

        Assert.Equal(output.Length, summary.Bytes);
        using var json = JsonDocument.Parse(output.ToArray());
        var body = json.RootElement.GetProperty("body");
        Assert.Equal("gpt-4.1-mini", body.GetProperty("model").GetString());
        Assert.Equal(32, body.GetProperty("max_completion_tokens").GetInt32());
        Assert.Equal("value", body.GetProperty("metadata").GetProperty("tag").GetString());
        var schema = body.GetProperty("tools")[0].GetProperty("function").GetProperty("parameters");
        Assert.Equal("string", schema.GetProperty("properties").GetProperty("q").GetProperty("type").GetString());
    }
}
