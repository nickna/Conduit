using Xunit;
using YamlDotNet.RepresentationModel;

namespace ConduitLLM.IntegrationTests.Tests;

public sealed class BatchOperationsMetricsProvisioningTests
{
    [Fact]
    public void GrafanaProvisionsAllSevenRulesAndReferencesFreshFleetGauges()
    {
        var root = OpenAiSdkSmokeTests.FindRepositoryRoot();
        using var input = File.OpenText(Path.Combine(root, "grafana", "provisioning", "alerting", "batch-alerting-rules.yml"));
        var yaml = new YamlStream();
        yaml.Load(input);
        var group = Assert.Single((YamlSequenceNode)yaml.Documents.Single().RootNode["groups"]);
        var rules = ((YamlSequenceNode)group["rules"]).ToDictionary(r => r["uid"].ToString());
        Assert.Equal(7, rules.Count);
        foreach (var (id, metric) in new Dictionary<string, string>
        {
            ["queue"] = "queue_oldest_seconds", ["poll"] = "stalled_polls", ["provider"] = "provider_failures_total",
            ["items"] = "item_outcomes_total", ["holds"] = "held_dollars", ["settlement"] = "unresolved_settlements",
            ["stale"] = "snapshot_timestamp_seconds"
        })
        {
            var rule = rules["conduit-batch-" + id];
            var data = (YamlSequenceNode)rule["data"];
            var query = data[0]["model"]["expr"].ToString();
            Assert.Contains("conduit_batch_" + metric, query);
            Assert.Equal("prometheus", data[0]["datasourceUid"].ToString());
            Assert.Equal("true", data[0]["model"]["instant"].ToString());
            Assert.Equal(rule["condition"].ToString(), data[1]["refId"].ToString());
            Assert.Equal("threshold", data[1]["model"]["type"].ToString());
            Assert.EndsWith("/docs/operations/batch-rollout.md", rule["annotations"]["runbook_url"].ToString());
            if (id is "queue" or "poll" or "holds" or "settlement")
                Assert.Contains("topk(1, conduit_batch_snapshot_timestamp_seconds", query);
            if (id is "items" or "provider")
                Assert.Contains("sum by (provider) (increase(", query);
        }
    }
}
