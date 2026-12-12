using System;

using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Messaging.Wolverine;

using AwesomeAssertions;

using Xunit;

namespace ConduitLLM.Tests.Messaging
{
    /// <summary>
    /// Tests for the Wolverine translation of the tuned endpoint descriptors (#926):
    /// the retry-cooldown expansion and strict ordering.
    /// </summary>
    public class WolverineEndpointPolicyTests
    {
        [Fact]
        public void ComputeRetryCooldowns_Immediate_AllZero()
        {
            var cooldowns = WolverineEndpointPolicy.ComputeRetryCooldowns(RetryPolicy.Immediate(3));

            cooldowns.Should().Equal(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);
        }

        [Fact]
        public void ComputeRetryCooldowns_Incremental_LinearBackoff()
        {
            // video-generation-events: Incremental(3, 2s, 5s)
            var cooldowns = WolverineEndpointPolicy.ComputeRetryCooldowns(
                ConduitEndpointPolicies.VideoGeneration.Retry!);

            cooldowns.Should().Equal(
                TimeSpan.FromSeconds(2),
                TimeSpan.FromSeconds(7),
                TimeSpan.FromSeconds(12));
        }

        [Fact]
        public void ComputeRetryCooldowns_Exponential_DoublingCappedAtMax()
        {
            var cooldowns = WolverineEndpointPolicy.ComputeRetryCooldowns(
                RetryPolicy.Exponential(3, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(2)));

            cooldowns.Should().Equal(
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(3),
                TimeSpan.FromSeconds(7));
        }

        [Fact]
        public void ComputeRetryCooldowns_Exponential_CapsAtMaxInterval()
        {
            var cooldowns = WolverineEndpointPolicy.ComputeRetryCooldowns(
                RetryPolicy.Exponential(5, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(2)));

            cooldowns.Should().Equal(
                TimeSpan.FromSeconds(1),   // 1 + 2·(2⁰·2−2)/... = 1 + 2·1−2 → 1
                TimeSpan.FromSeconds(3),   // 1 + 2·(2¹−1) = 3
                TimeSpan.FromSeconds(7),   // 1 + 2·(2²−1) = 7
                TimeSpan.FromSeconds(10),  // 1 + 2·(2³−1) = 15 → capped 10
                TimeSpan.FromSeconds(10)); // capped
        }

        [Fact]
        public void Topology_StrictOrderingEndpoints_MatchTheRabbitMqSemantics()
        {
            // The two endpoints that relied on RabbitMQ single-active-consumer must map
            // to Wolverine strict ordering; webhook/video must not.
            ConduitEndpointPolicies.SpendUpdate.SingleActiveConsumer.Should().BeTrue();
            ConduitEndpointPolicies.ImageGeneration.SingleActiveConsumer.Should().BeTrue();
            ConduitEndpointPolicies.WebhookDelivery.SingleActiveConsumer.Should().BeFalse();
            ConduitEndpointPolicies.VideoGeneration.SingleActiveConsumer.Should().BeFalse();
        }
    }
}
