using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Exceptions;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Functions.Models;
using ConduitLLM.Functions.Security;
using ConduitLLM.Functions.Services;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
using Microsoft.Extensions.Logging;
using Moq;

namespace ConduitLLM.Tests.Functions.Services;

public sealed class FunctionExecutionAuthorizationTests
{
    private const int ConfigurationId = 7;
    private const int VirtualKeyId = 11;

    [Fact]
    public async Task ExecuteAsync_UnentitledKeyStopsBeforeConfigurationAndCredentials()
    {
        var fixture = new Fixture();
        fixture.VirtualKeys
            .Setup(store => store.GetByIdAsync(VirtualKeyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(KeyWithAccess("8"));

        await Assert.ThrowsAsync<FunctionAccessDeniedException>(() => fixture.Service.ExecuteAsync(
            ConfigurationId, VirtualKeyId, []));

        fixture.Configurations.Verify(repository => repository.GetByIdAsync(
            It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Credentials.Verify(repository => repository.GetByProviderTypeAsync(
            It.IsAny<FunctionProviderType>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Client.Verify(client => client.ExecuteAsync(
            It.IsAny<Dictionary<string, object>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_RevokedBeforeDispatchNeverCallsProvider()
    {
        var fixture = new Fixture();
        fixture.VirtualKeys
            .SetupSequence(store => store.GetByIdAsync(VirtualKeyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(KeyWithAccess("7"))
            .ReturnsAsync(KeyWithAccess(null));

        await Assert.ThrowsAsync<FunctionAccessDeniedException>(() => fixture.Service.ExecuteAsync(
            ConfigurationId, VirtualKeyId, []));

        fixture.Client.Verify(client => client.ExecuteAsync(
            It.IsAny<Dictionary<string, object>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_EntitledKeyPreservesProviderExecution()
    {
        var fixture = new Fixture();
        fixture.VirtualKeys
            .Setup(store => store.GetByIdAsync(VirtualKeyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(KeyWithAccess("7"));

        var execution = await fixture.Service.ExecuteAsync(ConfigurationId, VirtualKeyId, []);

        Assert.Equal(ExecutionState.Completed, execution.State);
        fixture.Client.Verify(client => client.ExecuteAsync(
            It.IsAny<Dictionary<string, object>>(), "secret", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    private static VirtualKeyRuntimeRecord KeyWithAccess(string? allowedIds) => new()
    {
        Id = VirtualKeyId,
        KeyName = "fixture",
        KeyHash = "hash",
        IsEnabled = true,
        AllowedFunctionConfigurationIds = allowedIds,
        Group = new VirtualKeyGroupRuntimeRecord { Id = 1, GroupName = "fixture" }
    };

    private sealed class Fixture
    {
        public Mock<IFunctionConfigurationRepository> Configurations { get; } = new();
        public Mock<IFunctionCredentialRepository> Credentials { get; } = new();
        public Mock<IFunctionExecutionRepository> Executions { get; } = new();
        public Mock<IFunctionCostCalculationService> Costs { get; } = new();
        public Mock<IFunctionClientFactory> Clients { get; } = new();
        public Mock<IFunctionClient> Client { get; } = new();
        public Mock<IVirtualKeyRuntimeStore> VirtualKeys { get; } = new();
        public FunctionExecutionService Service { get; }

        public Fixture()
        {
            Configurations.Setup(repository => repository.GetByIdAsync(
                    ConfigurationId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new FunctionConfiguration
                {
                    Id = ConfigurationId,
                    ConfigurationName = "authorized search",
                    ProviderType = FunctionProviderType.Exa,
                    Purpose = FunctionPurpose.Search,
                    IsEnabled = true
                });
            Credentials.Setup(repository => repository.GetByProviderTypeAsync(
                    FunctionProviderType.Exa, It.IsAny<CancellationToken>()))
                .ReturnsAsync([
                    new FunctionCredential
                    {
                        ProviderType = FunctionProviderType.Exa,
                        ApiKey = "secret",
                        IsEnabled = true
                    }
                ]);
            Executions.Setup(repository => repository.CreateAsync(
                    It.IsAny<FunctionExecution>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((FunctionExecution execution, CancellationToken _) => execution.Id);
            Executions.Setup(repository => repository.UpdateAsync(
                    It.IsAny<FunctionExecution>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            Costs.Setup(service => service.EstimateCostAsync(
                    ConfigurationId, It.IsAny<Dictionary<string, object>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(0.1m);
            Costs.Setup(service => service.CalculateCostAsync(
                    ConfigurationId, It.IsAny<FunctionExecutionUsage>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(0.2m);
            Clients.Setup(factory => factory.GetClientAsync(FunctionProviderType.Exa, ConfigurationId))
                .ReturnsAsync(Client.Object);
            Client.Setup(client => client.ExecuteAsync(
                    It.IsAny<Dictionary<string, object>>(), "secret", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new FunctionExecutionResult
                {
                    IsSuccess = true,
                    ResponseJson = "{}",
                    HttpStatusCode = 200
                });
            Client.Setup(client => client.CalculateUsageFromResponse(
                    It.IsAny<Dictionary<string, object>>(), It.IsAny<FunctionExecutionResult>()))
                .Returns(new FunctionExecutionUsage { ResultCount = 1 });

            var protector = new Mock<IFunctionCredentialProtector>();
            protector.Setup(value => value.Reveal("secret")).Returns("secret");

            Service = FunctionExecutionService.CreateAuthorizedWithIdempotency(
                Configurations.Object,
                Credentials.Object,
                Executions.Object,
                Costs.Object,
                Clients.Object,
                protector.Object,
                Mock.Of<ILogger<FunctionExecutionService>>(),
                Mock.Of<IFunctionExecutionIdempotencyStore>(),
                VirtualKeys.Object);
        }
    }
}
