using System.Data.Common;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Persistence;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace ConduitLLM.Tests.Configuration.Repositories;

public sealed class AdminPaginationRepositoryTests
{
    [Fact]
    public async Task RequestLogs_FilterBeforeCountingAndPaging()
    {
        await using var database = new SqliteTestDatabase();
        var logs = new RequestLogRepository(database.CreateDbContextFactory(), NullLogger<RequestLogRepository>.Instance);
        var now = DateTime.UtcNow;
        database.Seed(db =>
        {
            db.VirtualKeyGroups.Add(new VirtualKeyGroup { Id = 1, GroupName = "Group" });
            db.VirtualKeys.AddRange(CreateKey(1, "One"), CreateKey(2, "Two"));
            db.RequestLogs.AddRange(Enumerable.Range(1, 53).Select(i => new RequestLog
            {
                Id = i,
                VirtualKeyId = i == 3 ? 2 : 1,
                ModelName = i <= 3 ? "GPT-4-mini" : "other",
                Timestamp = now,
                StatusCode = i switch { 1 => 500, 2 => 503, 3 => 429, _ => 201 }
            }));
            db.SaveChanges();
        });

        var from = now.AddDays(-1);
        var to = now.AddDays(1);
        var exact = await logs.GetByDateRangePaginatedAsync(from, to, 1, 50, "gpt-4", 1, 500, 500);
        Assert.Equal(1, exact.TotalCount);
        Assert.Equal(1, Assert.Single(exact.Logs).Id);
        var partialAlias = await logs.GetByDateRangePaginatedAsync(from, to, 1, 50, "GPT-4", exactModel: true);
        Assert.Empty(partialAlias.Logs);
        var fullAlias = await logs.GetByDateRangePaginatedAsync(from, to, 1, 50, "GPT-4-mini", exactModel: true);
        Assert.Equal(3, fullAlias.TotalCount);

        var errors = await logs.GetByDateRangePaginatedAsync(from, to, 1, 2, minStatus: 400, maxStatus: 599);
        Assert.Equal(3, errors.TotalCount);
        Assert.Equal(new[] { 3, 2 }, errors.Logs.Select(l => l.Id));
        var keyed = await logs.GetByDateRangePaginatedAsync(from, to, 1, 50, "gpt-4", 1);
        Assert.Equal(new[] { 2, 1 }, keyed.Logs.Select(l => l.Id));
    }

    [Fact]
    public async Task Models_PageFilteredRootsBeforeLoadingTheirDetails()
    {
        var reads = new ReadTrace();
        await using var database = new SqliteTestDatabase(reads);
        var models = new ModelRepository(database.CreateDbContextFactory(), NullLogger<ModelRepository>.Instance);
        database.Seed(db =>
        {
            db.ModelAuthors.Add(new ModelAuthor { Id = 1, Name = "Author" });
            db.ModelSeries.Add(new ModelSeries { Id = 1, Name = "Series", AuthorId = 1 });
            db.Models.AddRange(
                CreateModel(9, "Test A"), CreateModel(8, "Test B"), CreateModel(4, "Test B"),
                CreateModel(6, "Test B"), CreateModel(2, "Test C"),
                CreateModel(3, "Other"), CreateModel(5, "Test B", chat: false),
                CreateModel(7, "Test B", hasProvider: false));
            db.ModelProviderTypeAssociations.Add(new ModelProviderTypeAssociation { ModelId = 6, Identifier = "extra" });
            db.SaveChanges();
        });

        var items = await reads.CheckSecondPageAsync(
            page => models.GetPaginatedWithFilterAsync(page, 2, "test", "chat", true), 5, nameof(Model.Name));

        Assert.Equal(new[] { 6, 8 }, items.Select(m => m.Id));
        Assert.All(items, model => Assert.Equal("Author", model.Series.Author.Name));
        Assert.Equal(2, items[0].Identifiers.Count);
        Assert.Single(items[1].Identifiers);

        var all = await models.GetPaginatedWithFilterAsync(search: "test", capability: "chat", hasProviders: true);
        Assert.Equal(5, all.TotalCount);
        Assert.Equal(new[] { 9, 4, 6, 8, 2 }, all.Items.Select(m => m.Id));
    }

    [Fact]
    public async Task Authors_PageInNameOrder()
    {
        var reads = new ReadTrace();
        await using var database = new SqliteTestDatabase(reads);
        var authors = new ModelAuthorRepository(database.CreateDbContextFactory(), NullLogger<ModelAuthorRepository>.Instance);
        database.Seed(db =>
        {
            db.ModelAuthors.AddRange(
                new ModelAuthor { Id = 1, Name = "D" }, new ModelAuthor { Id = 2, Name = "A" },
                new ModelAuthor { Id = 3, Name = "C" }, new ModelAuthor { Id = 4, Name = "B" });
            db.SaveChanges();
        });

        var items = await reads.CheckSecondPageAsync(
            page => authors.GetPaginatedAsync(page, 2), 4, nameof(ModelAuthor.Name));

        Assert.Equal(new[] { 3, 1 }, items.Select(a => a.Id));
    }

    [Theory]
    [InlineData(false, 5, 4, 6)]
    [InlineData(true, 4, 6, 8)]
    public async Task VirtualKeys_PageByNameThenIdWithinFilter(bool filterGroup, int total, int firstId, int secondId)
    {
        var reads = new ReadTrace();
        await using var database = new SqliteTestDatabase(reads);
        var keys = new VirtualKeyRepository(database.CreateDbContextFactory(), NullLogger<VirtualKeyRepository>.Instance);
        database.Seed(db =>
        {
            db.VirtualKeyGroups.AddRange(
                new VirtualKeyGroup { Id = 1, GroupName = "One" },
                new VirtualKeyGroup { Id = 2, GroupName = "Two" });
            db.VirtualKeys.AddRange(
                CreateKey(9, "A"), CreateKey(8, "B"), CreateKey(4, "B"), CreateKey(6, "B"),
                CreateKey(2, "Another", groupId: 2));
            db.SaveChanges();
        });

        var items = await reads.CheckSecondPageAsync(
            page => filterGroup ? keys.GetByVirtualKeyGroupIdPaginatedAsync(1, page, 2) : keys.GetPaginatedAsync(page, 2),
            total, nameof(VirtualKey.KeyName));

        Assert.Equal(new[] { firstId, secondId }, items.Select(key => key.Id));
        Assert.All(items, key => Assert.Equal("One", key.VirtualKeyGroup.GroupName));
    }

    [Fact]
    public async Task Providers_PageByTypeThenIdAndIncludeCredentials()
    {
        var reads = new ReadTrace();
        await using var database = new SqliteTestDatabase(reads);
        var providers = new ProviderRepository(database.CreateDbContextFactory(), NullLogger<ProviderRepository>.Instance);
        database.Seed(db =>
        {
            for (var id = 1; id <= 4; id++)
            {
                db.Providers.Add(new Provider
                {
                    Id = id, ProviderName = $"provider-{id}",
                    ProviderType = id == 4 ? ProviderType.OpenAI : ProviderType.OpenRouter
                });
            }
            db.ProviderKeyCredentials.Add(new ProviderKeyCredential { ProviderId = 2, KeyName = "included" });
            db.SaveChanges();
        });

        var items = await reads.CheckSecondPageAsync(
            page => providers.GetPaginatedAsync(page, 2), 4, nameof(Provider.ProviderType));

        Assert.Equal(new[] { 2, 3 }, items.Select(p => p.Id));
        Assert.Equal("included", Assert.Single(items[0].ProviderKeyCredentials).KeyName);
    }

    [Fact]
    public async Task Tasks_PageActiveRowsInStateByUpdatedAtThenId()
    {
        var reads = new ReadTrace();
        await using var database = new SqliteTestDatabase(reads);
        var tasks = new AsyncTaskRepository(database.CreateDbContextFactory(), NullLogger<AsyncTaskRepository>.Instance);
        await database.SeedAsync(DurableLifecycleTestData.SeedRequiredGraphAsync);
        database.Seed(db =>
        {
            var now = DateTime.UtcNow;
            var archived = DurableLifecycleTestData.NewAsyncTask("archived", now);
            archived.IsArchived = true;
            db.AsyncTasks.AddRange(archived, DurableLifecycleTestData.NewAsyncTask("other", now, state: 1),
                DurableLifecycleTestData.NewAsyncTask("a", now),
                DurableLifecycleTestData.NewAsyncTask("b", now),
                DurableLifecycleTestData.NewAsyncTask("c", now),
                DurableLifecycleTestData.NewAsyncTask("newest", now.AddMinutes(1)));
            db.SaveChanges();
        });

        var items = await reads.CheckSecondPageAsync(
            page => tasks.GetByStateAsync(0, page, 2), 4, nameof(AsyncTask.UpdatedAt), descending: true);

        Assert.Equal(new[] { "b", "c" }, items.Select(task => task.Id));
    }

    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 4)]
    public async Task Notifications_PageAfterFilteringAndBreakCreatedAtTies(bool unreadOnly, int total)
    {
        var reads = new ReadTrace();
        await using var database = new SqliteTestDatabase(reads);
        var notifications = new NotificationRepository(database.CreateDbContextFactory(), NullLogger<NotificationRepository>.Instance);
        database.Seed(db =>
        {
            var now = DateTime.UtcNow;
            foreach (var id in new[] { 5, 3, 2, 1, 4 })
                db.Notifications.Add(new Notification
                {
                    Id = id, Message = $"notice-{id}", IsRead = id == 1,
                    CreatedAt = id == 5 ? now.AddMinutes(1) : now
                });
            db.SaveChanges();
        });

        var page = await reads.CheckSecondPageAsync(
            number => unreadOnly
                ? notifications.GetUnreadPaginatedAsync(number, 2)
                : notifications.GetPaginatedAsync(number, 2),
            total, nameof(Notification.CreatedAt), descending: true);

        Assert.Equal(unreadOnly ? new[] { 3, 4 } : new[] { 2, 3 }, page.Select(n => n.Id));
    }

    [Fact]
    public async Task FunctionHistory_AppliesAllFiveFiltersInSqlBeforePagingAndSkipsConfigurationDetails()
    {
        var reads = new ReadTrace();
        await using var database = new SqliteTestDatabase(reads);
        var executions = new FunctionExecutionRepository(
            database.CreateDbContextFactory(), NullLogger<FunctionExecutionRepository>.Instance);
        await database.SeedAsync(DurableLifecycleTestData.SeedRequiredGraphAsync);
        static Guid Id(int i) => Guid.Parse($"00000000-0000-0000-0000-{i:000000000000}");
        database.Seed(db =>
        {
            var now = DateTime.UtcNow.AddHours(-2);
            foreach (var i in new[] { 8, 7, 6, 5, 4, 3, 2, 1 })
            {
                var execution = DurableLifecycleTestData.NewFunctionExecution(
                    i > 4 ? now.AddMinutes(1) : now,
                    i > 4 ? ExecutionState.Failed : ExecutionState.Pending, Id(i));
                execution.LeasedBy = "worker";
                execution.LeaseExpiryTime = now;
                execution.NextRetryAt = now;
                db.FunctionExecutions.Add(execution);
            }
            db.SaveChanges();
        });

        async Task Check(FunctionExecutionFilter filter, int total, int firstId, string field, bool descending = false)
        {
            var page = await reads.CheckSecondPageAsync(
                number => executions.GetHistoryPageAsync(filter, number, 2), total, field, descending);
            Assert.Equal(new[] { Id(firstId), Id(firstId + 1) }, page.Select(e => e.Id));
            Assert.All(page, e => Assert.Null(e.FunctionConfiguration));
        }

        await Check(new FunctionExecutionFilter.ByVirtualKey(DurableLifecycleTestData.VirtualKeyId),
            8, 7, nameof(FunctionExecution.RequestedAt), descending: true);
        await Check(new FunctionExecutionFilter.ByConfiguration(DurableLifecycleTestData.FunctionConfigurationId),
            8, 7, nameof(FunctionExecution.RequestedAt), descending: true);
        await Check(new FunctionExecutionFilter.ByState(ExecutionState.Pending), 4, 3, nameof(FunctionExecution.RequestedAt));
        await Check(new FunctionExecutionFilter.ExpiredLeases(), 4, 3, nameof(FunctionExecution.LeaseExpiryTime));
        await Check(new FunctionExecutionFilter.ReadyForRetry(), 4, 7, nameof(FunctionExecution.NextRetryAt));
        Assert.Empty((await executions.GetHistoryPageAsync(new FunctionExecutionFilter.ByVirtualKey(-1), 1, 2)).Items);
        Assert.Empty((await executions.GetHistoryPageAsync(new FunctionExecutionFilter.ByConfiguration(-1), 1, 2)).Items);
    }

    private static Model CreateModel(int id, string name, bool chat = true, bool hasProvider = true)
    {
        var model = new Model { Id = id, Name = name, ModelSeriesId = 1, SupportsChat = chat };
        if (hasProvider)
            model.Identifiers.Add(new ModelProviderTypeAssociation { Identifier = $"model-{id}" });
        return model;
    }

    private static VirtualKey CreateKey(int id, string name, int groupId = 1) =>
        new() { Id = id, KeyName = name, VirtualKeyGroupId = groupId, KeyHash = $"hash-{id}" };

    private sealed class ReadTrace : DbCommandInterceptor
    {
        private readonly List<string> _commands = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            _commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public async Task<List<T>> CheckSecondPageAsync<T>(
            Func<int, Task<(List<T> Items, int TotalCount)>> fetchPage, int total, string sortField, bool descending = false)
        {
            _commands.Clear();
            var result = await fetchPage(2);
            Assert.Equal(total, result.TotalCount);
            Assert.Collection(_commands,
                count => Assert.Contains("COUNT(", count),
                page =>
                {
                    var direction = descending ? " DESC" : "";
                    Assert.Matches($"ORDER BY \\S+\\.\"{sortField}\"{direction}, \\S+\\.\"Id\"", page);
                    Assert.Contains("LIMIT ", page);
                    Assert.Contains(" OFFSET ", page);
                });

            // With two rows per page, cover both the first missing page and a 32-bit offset overflow.
            foreach (var page in new[] { (total + 1) / 2 + 1, int.MaxValue })
            {
                _commands.Clear();
                var empty = await fetchPage(page);
                Assert.Empty(empty.Items);
                Assert.Equal(total, empty.TotalCount);
                Assert.Contains("COUNT(", Assert.Single(_commands));
            }

            return result.Items;
        }
    }
}
