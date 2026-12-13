using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ConduitLLM.Core.Diagnostics;

/// <summary>HTTP readiness probes and service heartbeats include untagged checks by default.</summary>
public static class ReadinessChecks
{
    public static bool Includes(HealthCheckRegistration check) =>
        check.Tags.Count == 0 || check.Tags.Contains("ready");
}
