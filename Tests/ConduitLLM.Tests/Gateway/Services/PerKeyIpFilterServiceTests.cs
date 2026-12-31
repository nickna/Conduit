using ConduitLLM.Configuration.Constants;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Caching;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Gateway.Interfaces;

using AwesomeAssertions;

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;

namespace ConduitLLM.Tests.Gateway.Services
{
    /// <summary>
    /// Unit tests for per-virtual-key IP filtering in <see cref="IpFilterService"/>.
    /// </summary>
    [Trait("Category", "Unit")]
    [Trait("Component", "Security")]
    public class PerKeyIpFilterServiceTests : IDisposable
    {
        private readonly ServiceProvider _host = new ServiceCollection()
            .AddConduitApplicationCache(new ConfigurationBuilder().Build(), "test", "")
            .BuildServiceProvider();

        public void Dispose() => _host.Dispose();

        private static IpFilterEntity Rule(int vkId, string cidr, string type) =>
            new() { Id = vkId * 100, VirtualKeyId = vkId, IpAddressOrCidr = cidr, FilterType = type, IsEnabled = true };

        private IpFilterService BuildService(params IpFilterEntity[] perKeyFilters) =>
            BuildService(NullLogger<IpFilterService>.Instance, perKeyFilters);

        private IpFilterService BuildService(ILogger<IpFilterService> logger, params IpFilterEntity[] perKeyFilters) =>
            BuildService(logger, Array.Empty<IpFilterEntity>(), perKeyFilters);

        private IpFilterService BuildService(ILogger<IpFilterService> logger, IpFilterEntity[] globalFilters,
            IpFilterEntity[] perKeyFilters)
        {
            var repo = new Mock<IIpFilterRepository>();
            repo.Setup(r => r.GetEnabledAsync(default)).ReturnsAsync(globalFilters);
            repo.Setup(r => r.GetEnabledPerKeyAsync(default))
                .ReturnsAsync(perKeyFilters);

            var globalSettings = new Mock<IGlobalSettingsCacheService>();
            return new IpFilterService(
                repo.Object,
                globalSettings.Object,
                _host.GetRequiredService<IMemoryCache>(),
                _host.GetRequiredService<ApplicationCacheGeneration>(),
                logger);
        }

        /// <summary>Records every formatted log message so tests can inspect what reached the log.</summary>
        private sealed class CapturingLogger<T> : ILogger<T>
        {
            public List<string> Messages { get; } = new();

            IDisposable? ILogger.BeginScope<TState>(TState state) => null;

            bool ILogger.IsEnabled(LogLevel logLevel) => true;

            void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                Messages.Add(formatter(state, exception));
            }
        }

        [Fact]
        public async Task IsIpAllowedForVirtualKeyAsync_KeyWithNoRules_Allows()
        {
            var service = BuildService(Rule(1, "192.168.1.0/24", IpFilterConstants.WHITELIST));

            // Key 2 has no per-key rules → unrestricted.
            var allowed = await service.IsIpAllowedForVirtualKeyAsync("8.8.8.8", virtualKeyId: 2);

            allowed.Should().BeTrue();
        }

        [Fact]
        public async Task IsIpAllowedForVirtualKeyAsync_KeyWhitelist_Match_Allows()
        {
            var service = BuildService(Rule(1, "192.168.1.0/24", IpFilterConstants.WHITELIST));

            var allowed = await service.IsIpAllowedForVirtualKeyAsync("192.168.1.5", virtualKeyId: 1);

            allowed.Should().BeTrue();
        }

        [Fact]
        public async Task IsIpAllowedForVirtualKeyAsync_KeyWhitelist_NoMatch_Denies()
        {
            var service = BuildService(Rule(1, "192.168.1.0/24", IpFilterConstants.WHITELIST));

            // The key's whitelist is restrictive: any IP not listed is denied for THIS key.
            var allowed = await service.IsIpAllowedForVirtualKeyAsync("8.8.8.8", virtualKeyId: 1);

            allowed.Should().BeFalse();
        }

        [Fact]
        public async Task IsIpAllowedForVirtualKeyAsync_KeyBlacklist_DeniesListed_AllowsOthers()
        {
            var service = BuildService(Rule(1, "10.0.0.0/8", IpFilterConstants.BLACKLIST));

            (await service.IsIpAllowedForVirtualKeyAsync("10.0.0.5", virtualKeyId: 1)).Should().BeFalse();
            (await service.IsIpAllowedForVirtualKeyAsync("8.8.8.8", virtualKeyId: 1)).Should().BeTrue();
        }

        [Fact]
        public async Task IsIpAllowedForVirtualKeyAsync_OneKeysRulesDoNotAffectAnother()
        {
            // Key 1 is restricted to 192.168.1.0/24; key 2 has its own blacklist. They must not cross-apply.
            var service = BuildService(
                Rule(1, "192.168.1.0/24", IpFilterConstants.WHITELIST),
                Rule(2, "203.0.113.0/24", IpFilterConstants.BLACKLIST));

            // 8.8.8.8 is denied for key 1 (whitelist) but allowed for key 2 (only 203.0.113.x blocked).
            (await service.IsIpAllowedForVirtualKeyAsync("8.8.8.8", virtualKeyId: 1)).Should().BeFalse();
            (await service.IsIpAllowedForVirtualKeyAsync("8.8.8.8", virtualKeyId: 2)).Should().BeTrue();
        }

        [Fact]
        public async Task IsIpAllowedForVirtualKeyAsync_DenyRuleDescriptionWithLineBreaks_IsNotLogged()
        {
            const string marker = "MULTILINE-DESCRIPTION-MARKER";
            var rule = Rule(1, "10.0.0.0/8", IpFilterConstants.BLACKLIST);
            rule.Description = $"internal note\r\n{marker}\nsecond line";
            var logger = new CapturingLogger<IpFilterService>();
            var service = BuildService(logger, rule);

            var allowed = await service.IsIpAllowedForVirtualKeyAsync("10.0.0.5", virtualKeyId: 1);

            allowed.Should().BeFalse();
            var logged = string.Join("\n", logger.Messages);
            logged.Should().Contain("denied for virtual key");
            Assert.DoesNotContain(marker, logged);
        }

        [Fact]
        public async Task IsIpAllowedAsync_DenyRuleDescriptionWithLineBreaks_IsNotLogged()
        {
            const string marker = "MULTILINE-DESCRIPTION-MARKER";
            var rule = new IpFilterEntity
            {
                Id = 900,
                IpAddressOrCidr = "10.0.0.0/8",
                FilterType = IpFilterConstants.BLACKLIST,
                IsEnabled = true,
                Description = $"internal note\r\n{marker}\nsecond line"
            };
            var logger = new CapturingLogger<IpFilterService>();
            var service = BuildService(logger, new[] { rule }, Array.Empty<IpFilterEntity>());

            var allowed = await service.IsIpAllowedAsync("10.0.0.5");

            allowed.Should().BeFalse();
            var logged = string.Join("\n", logger.Messages);
            logged.Should().Contain("denied by database IP filter");
            Assert.DoesNotContain(marker, logged);
        }
    }
}
