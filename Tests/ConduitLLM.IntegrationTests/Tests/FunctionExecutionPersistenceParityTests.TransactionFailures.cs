using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;

using Npgsql;

using Xunit;

namespace ConduitLLM.IntegrationTests.Tests;

public sealed partial class FunctionExecutionPersistenceParityTests
{
    [Theory]
    [InlineData(PostgresErrorCodes.SerializationFailure, false)]
    [InlineData(PostgresErrorCodes.SerializationFailure, true)]
    [InlineData(PostgresErrorCodes.DeadlockDetected, false)]
    [InlineData(PostgresErrorCodes.DeadlockDetected, true)]
    public Task TransactionAbortIsNeverAStaleSnapshot(string sqlState, bool retry) =>
        InSchemaAsync(async (connectionString, efSource, _) =>
        {
            var factory = new ContextFactory(efSource, retry);
            var repository = new FunctionExecutionRepository(factory, NullLogger<FunctionExecutionRepository>.Instance);
            IFunctionExecutionRuntimeWriter[] writers =
                [new LegacyWriter(repository), new EfFunctionExecutionRuntimeWriter(factory)];
            foreach (var writer in writers)
            {
                var row = Snapshot(true);
                await writer.CreateAsync(row);
                await FailUpdatesAsync(efSource, sqlState, retry ? 2 : 1);

                var error = await Record.ExceptionAsync(() => writer.UpdateAsync(row));
                if (retry) error = Assert.IsType<RetryLimitExceededException>(error).InnerException;
                var abort = Assert.IsType<DbUpdateConcurrencyException>(error);
                Assert.Equal(sqlState, Assert.IsType<PostgresException>(abort.InnerException).SqlState);
                Assert.Equal(7, row.Version);
                await AssertRowAsync(connectionString, row);

                Assert.True(await writer.UpdateAsync(row));
                Assert.Equal(8, row.Version);
                await AssertRowAsync(connectionString, row);
            }
        });

    [Theory]
    [InlineData(PostgresErrorCodes.SerializationFailure)]
    [InlineData(PostgresErrorCodes.DeadlockDetected)]
    public Task FailedResultWritePreservesIncurredCostWithoutRepeatingProvider(string sqlState) =>
        InSchemaAsync(async (connectionString, efSource, source) =>
        {
            await FailUpdatesAsync(efSource, sqlState, 1);
            var client = new CompetingServiceProvider(_ => Task.CompletedTask);
            var logger = new ServiceConcurrencyLogger();
            var reader = new Mock<IFunctionExecutionRuntimeReader>(MockBehavior.Strict);
            var service = CreateCompetingExecutionService(1, efSource, source, client, reader.Object, logger);

            var result = await service.ExecuteAsync(1, 9007, new() { ["query"] = "one provider call" });

            Assert.Equal(1, client.Calls);
            Assert.Equal(1, client.UsageCalculations);
            Assert.Contains(logger.Entries, entry => entry.Exception?.GetBaseException() is PostgresException pg &&
                pg.SqlState == sqlState);
            Assert.Equal(ExecutionState.Failed, result.State);
            Assert.Equal(ServiceIncurredCost, result.ActualCost);
            Assert.Equal(ServiceProviderResponse, result.ResponseJson);
            Assert.Equal(2, result.Version);
            var stored = await ReadAsync(connectionString, result.Id);
            Assert.NotNull(stored);
            Assert.Equal(result.State, stored.State);
            Assert.Equal(result.ActualCost, stored.ActualCost);
            Assert.Equal(result.Version, stored.Version);
            Assert.Equal(result.ErrorMessage, stored.ErrorMessage);
            reader.VerifyNoOtherCalls();
        });

    private static async Task FailUpdatesAsync(NpgsqlDataSource source, string sqlState, int count)
    {
        // Sequences survive rollback, so exactly the requested number of UPDATE
        // attempts abort even when the provider retries on a fresh connection.
        await using var command = source.CreateCommand($"""
            CREATE SEQUENCE IF NOT EXISTS update_attempts;
            ALTER SEQUENCE update_attempts RESTART WITH 1;
            CREATE OR REPLACE FUNCTION fail_update() RETURNS trigger LANGUAGE plpgsql AS $body$
            BEGIN
                IF nextval('update_attempts') <= {count} THEN
                    RAISE EXCEPTION USING ERRCODE = '{sqlState}', MESSAGE = 'Injected transaction abort';
                END IF;
                RETURN NEW;
            END;
            $body$;
            CREATE OR REPLACE TRIGGER fail_update BEFORE UPDATE ON "FunctionExecutions"
                FOR EACH ROW EXECUTE FUNCTION fail_update();
            """);
        await command.ExecuteNonQueryAsync();
    }
}
