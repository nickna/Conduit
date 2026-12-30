#nullable enable

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.Tests.Configuration.Services;

[Trait("Category", "Unit")]
[Trait("Component", "CacheService")]
public sealed class GlobalSettingsCacheLoggingTests
{
    [Fact]
    public async Task InvalidateSettingAsync_ReplaceDeleteAndRecreate_LogsSanitizedKeyAndOutcomeWithoutValues()
    {
        const string key = "Synthetic\nSetting";
        const string original = "original-marker";
        const string replacement = "replacement-marker";
        const string created = "created-marker";
        var repository = new Mock<IGlobalSettingRepository>();
        repository.Setup(r => r.ListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new GlobalSetting { Key = key, Value = original }]);
        repository.SetupSequence(r => r.GetByKeyAsync(key, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GlobalSetting { Key = key, Value = replacement })
            .ReturnsAsync((GlobalSetting?)null)
            .ReturnsAsync((GlobalSetting?)null)
            .ReturnsAsync(new GlobalSetting { Key = key, Value = created })
            .ThrowsAsync(new InvalidOperationException("Synthetic failure"));
        using var services = new ServiceCollection().AddSingleton(repository.Object).BuildServiceProvider();
        var logger = new RecordingLogger();
        var cache = new GlobalSettingsCacheService(services.GetRequiredService<IServiceScopeFactory>(), logger);
        await cache.StartAsync(default);
        try
        {
            Assert.Equal(original, await cache.GetSettingValueAsync(key));
            await cache.InvalidateSettingAsync(key);
            Assert.Equal(replacement, await cache.GetSettingValueAsync(key));
            await cache.InvalidateSettingAsync(key);
            Assert.Null(await cache.GetSettingValueAsync(key));
            await cache.InvalidateSettingAsync(key);
            Assert.Null(await cache.GetSettingValueAsync(key));
            await cache.InvalidateSettingAsync(key);
            Assert.Equal(created, await cache.GetSettingValueAsync(key));
            await cache.InvalidateSettingAsync(key);
            Assert.Equal(created, await cache.GetSettingValueAsync(key));
        }
        finally
        {
            await cache.StopAsync(default);
        }

        var refreshes = logger.Entries.Where(entry => entry.Fields.ContainsKey("Key")).ToArray();
        Assert.Equal(5, refreshes.Length);
        Assert.All(refreshes, entry => Assert.Equal("Synthetic Setting", entry.Fields["Key"]));
        Assert.Equal("reloaded", refreshes[0].Fields["Outcome"]);
        Assert.Equal("removed", refreshes[1].Fields["Outcome"]);
        Assert.Equal("not found", refreshes[2].Fields["Outcome"]);
        Assert.Equal("added", refreshes[3].Fields["Outcome"]);
        Assert.Equal(LogLevel.Error, refreshes[4].Level);
        foreach (var entry in logger.Entries)
        {
            foreach (var text in entry.Fields.Select(field => $"{field.Key}={field.Value}").Append(entry.Message))
            {
                Assert.DoesNotContain(key, text);
                Assert.DoesNotContain(original, text);
                Assert.DoesNotContain(replacement, text);
                Assert.DoesNotContain(created, text);
            }
        }
    }

    private sealed record Entry(LogLevel Level, string Message, Dictionary<string, object?> Fields);

    private sealed class RecordingLogger : ILogger<GlobalSettingsCacheService>
    {
        public List<Entry> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(state).ToDictionary();
            Entries.Add(new Entry(logLevel, formatter(state, exception), fields));
        }
    }
}
