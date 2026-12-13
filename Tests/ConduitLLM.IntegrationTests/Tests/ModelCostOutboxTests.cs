using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.IntegrationTests.Infrastructure;
using ConduitLLM.Messaging.Wolverine;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;
using Wolverine.Runtime;

namespace ConduitLLM.IntegrationTests.Tests;

// Reuse the isolated Wolverine publisher and real PostgreSQL queues.
[Collection("Durable media dispatch")]
[Trait("Category", "Integration")]
public sealed class ModelCostOutboxTests(MediaDispatchFixture fixture)
{
    [Fact]
    public async Task RejectedWolverineEnvelopeRollsBackThePrice()
    {
        await fixture.ResetAsync();
        using var host = fixture.Host(worker: false);
        await host.StartAsync();
        try
        {
            var factory = new Mock<IDbContextFactory<ConduitDbContext>>();
            factory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(fixture.Db);
            var repository = new ModelCostRepository(factory.Object, NullLogger<ModelCostRepository>.Instance);
            var service = new AdminModelCostService(repository, Mock.Of<IRequestLogRepository>(),
                NullLogger<AdminModelCostService>.Instance,
                outbox: new ModelCostChangeOutbox(host.Services.GetRequiredService<IWolverineRuntime>()));
            var price = new CreateModelCostDto { CostName = $"outbox-{Guid.NewGuid():N}", InputCostPerMillionTokens = 2m };

            await fixture.SqlAsync("""
                CREATE FUNCTION reject_price_change() RETURNS trigger AS $$
                BEGIN RAISE EXCEPTION 'price outbox unavailable'; END; $$ LANGUAGE plpgsql;
                CREATE TRIGGER reject_price_change BEFORE INSERT ON wolverine_media_test.wolverine_outgoing_envelopes
                    FOR EACH ROW EXECUTE FUNCTION reject_price_change();
                """);
            try
            {
                var error = await Record.ExceptionAsync(() => service.CreateModelCostAsync(price));
                Assert.NotNull(error);
                Assert.Contains("price outbox unavailable", error.ToString());
                Assert.Null(await repository.GetByCostNameAsync(price.CostName));
            }
            finally
            {
                await fixture.SqlAsync("""
                    DROP TRIGGER reject_price_change ON wolverine_media_test.wolverine_outgoing_envelopes;
                    DROP FUNCTION reject_price_change();
                    """);
            }

            var saved = await service.CreateModelCostAsync(price);
            Assert.Equal(saved.Id, (await repository.GetByCostNameAsync(price.CostName))!.Id);
            Assert.True(await service.DeleteModelCostAsync(saved.Id));
            Assert.Null(await repository.GetByCostNameAsync(price.CostName));
        }
        finally
        {
            await host.StopAsync();
        }
    }
}
