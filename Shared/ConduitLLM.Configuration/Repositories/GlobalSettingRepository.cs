using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Utilities;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.Configuration.Repositories;

/// <summary>Selects a factory for detached reads using the repository's actual write factory.</summary>
public delegate IDbContextFactory<ConduitDbContext> SelectGlobalSettingReadFactory(
    IDbContextFactory<ConduitDbContext> ordinary);

/// <summary>
/// EF Core implementation of the explicit global-setting persistence contract.
/// </summary>
/// <remarks>
/// Global settings intentionally do not inherit <see cref="RepositoryBase{TEntity,TKey}"/>.
/// Each query is a complete, fixed operation so another backend can implement the
/// same contract without accepting expression trees or IQueryable delegates.
/// </remarks>
public sealed class GlobalSettingRepository : IGlobalSettingRepository
{
    private const int SlowQueryThresholdMs = 500;

    private readonly IDbContextFactory<ConduitDbContext> _dbContextFactory;
    private readonly IDbContextFactory<ConduitDbContext> _readFactory;
    private readonly ILogger<GlobalSettingRepository> _logger;

    /// <summary>
    /// Creates the EF Core implementation.
    /// </summary>
    public GlobalSettingRepository(
        IDbContextFactory<ConduitDbContext> dbContextFactory,
        ILogger<GlobalSettingRepository> logger)
    {
        _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
        _readFactory = _dbContextFactory;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Only detached reads can opt into a separate factory. Mutations always use the ordinary factory.</summary>
    public GlobalSettingRepository(
        IDbContextFactory<ConduitDbContext> dbContextFactory,
        ILogger<GlobalSettingRepository> logger,
        SelectGlobalSettingReadFactory selectReadFactory)
        : this(dbContextFactory, logger)
    {
        ArgumentNullException.ThrowIfNull(selectReadFactory);
        _readFactory = selectReadFactory(dbContextFactory);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GlobalSetting>> ListAsync(CancellationToken cancellationToken = default) =>
        await ExecuteAsync(
            context =>
            {
                var queryCancellationToken = cancellationToken;
                var queryContext = context;
                return queryContext.GlobalSettings
                    .AsNoTracking()
                    .OrderBy(setting => setting.Key)
                    .ToListAsync(queryCancellationToken);
            },
            "listing all settings",
            cancellationToken, _readFactory);

    /// <inheritdoc />
    public async Task<GlobalSetting?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        await ExecuteAsync(
            context =>
            {
                var queryId = id;
                var queryCancellationToken = cancellationToken;
                var queryContext = context;
                return queryContext.GlobalSettings
                    .AsNoTracking()
                    .FirstOrDefaultAsync(setting => setting.Id == queryId, queryCancellationToken);
            },
            $"getting by ID {id}",
            cancellationToken, _readFactory);

    /// <inheritdoc />
    public async Task<GlobalSetting?> GetByKeyAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        ValidateKey(key);

        return await ExecuteAsync(
            context =>
            {
                var queryKey = key;
                var queryCancellationToken = cancellationToken;
                var queryContext = context;
                return queryContext.GlobalSettings
                    .AsNoTracking()
                    .FirstOrDefaultAsync(setting => setting.Key == queryKey, queryCancellationToken);
            },
            $"getting by key {LoggingSanitizer.S(key)}",
            cancellationToken, _readFactory);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, string>> GetValuesByKeysAsync(
        IReadOnlyList<string> keys, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var requested = keys.ToArray();
        foreach (var key in requested)
            ValidateKey(key);
        cancellationToken.ThrowIfCancellationRequested();
        if (requested.Length == 0)
            return new Dictionary<string, string>(StringComparer.Ordinal);

        return await ExecuteAsync(
            context => context.GlobalSettings
                .AsNoTracking()
                .Where(setting => requested.Contains(setting.Key))
                .Select(setting => new KeyValuePair<string, string>(setting.Key, setting.Value))
                .ToDictionaryAsync(setting => setting.Key, setting => setting.Value,
                    StringComparer.Ordinal, cancellationToken),
            "reading selected settings", cancellationToken, _readFactory);
    }

    /// <inheritdoc />
    public async Task<int> CreateAsync(
        GlobalSetting setting,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(setting);
        ValidateKey(setting.Key);
        ArgumentNullException.ThrowIfNull(setting.Value);

        return await ExecuteAsync(async context =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var now = DateTime.UtcNow;
            if (setting.CreatedAt == default)
            {
                setting.CreatedAt = now;
            }

            setting.UpdatedAt = now;
            context.GlobalSettings.Add(setting);
            var saveCancellationToken = cancellationToken;
            await context.SaveChangesAsync(saveCancellationToken);
            return setting.Id;
        }, $"creating key {LoggingSanitizer.S(setting.Key)}", cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> UpdateAsync(
        GlobalSetting setting,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(setting);
        ValidateKey(setting.Key);
        ArgumentNullException.ThrowIfNull(setting.Value);

        return await ExecuteAsync(async context =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            setting.UpdatedAt = DateTime.UtcNow;
            context.GlobalSettings.Update(setting);
            var saveCancellationToken = cancellationToken;
            return await context.SaveChangesAsync(saveCancellationToken) > 0;
        }, $"updating ID {setting.Id}", cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> UpsertAsync(
        string key,
        string value,
        string? description = null,
        CancellationToken cancellationToken = default)
    {
        ValidateKey(key);
        ArgumentNullException.ThrowIfNull(value);

        return await ExecuteAsync(async context =>
        {
            var queryKey = key;
            var queryCancellationToken = cancellationToken;
            var queryContext = context;
            var existingSetting = await queryContext.GlobalSettings
                .FirstOrDefaultAsync(setting => setting.Key == queryKey, queryCancellationToken);
            var now = DateTime.UtcNow;

            if (existingSetting is null)
            {
                context.GlobalSettings.Add(new GlobalSetting
                {
                    Key = key,
                    Value = value,
                    Description = description,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }
            else
            {
                existingSetting.Value = value;
                existingSetting.UpdatedAt = now;
                if (description is not null)
                {
                    existingSetting.Description = description;
                }
            }

            var saveCancellationToken = cancellationToken;
            return await context.SaveChangesAsync(saveCancellationToken) > 0;
        }, $"upserting by key {LoggingSanitizer.S(key)}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<GlobalSettingChange>> UpsertManyAsync(
        IReadOnlyList<GlobalSettingWrite> settings, CancellationToken cancellationToken = default)
    {
        GlobalSettingWrite.ValidateBatch(settings);
        return ExecuteAsync<IReadOnlyList<GlobalSettingChange>>(async context =>
        {
            var keys = settings.Select(setting => setting.Key).ToArray();
            var existing = await context.GlobalSettings
                .Where(setting => keys.Contains(setting.Key))
                .ToDictionaryAsync(setting => setting.Key, cancellationToken);
            var now = DateTime.UtcNow;
            var pending = new List<(GlobalSetting Row, bool Created)>(settings.Count);
            foreach (var setting in settings)
            {
                var created = !existing.TryGetValue(setting.Key, out var row);
                if (row is null)
                {
                    row = new GlobalSetting { Key = setting.Key, CreatedAt = now };
                    context.GlobalSettings.Add(row);
                }
                else
                {
                    // A concurrent single-key edit must not leave half of this replacement in place.
                    context.Entry(row).Property(item => item.Value).IsModified = true;
                }
                row.Value = setting.Value;
                row.Description = setting.Description ?? row.Description;
                row.UpdatedAt = now;
                pending.Add((row, created));
            }

            // A single relational SaveChanges transaction covers every insert and update.
            await context.SaveChangesAsync(cancellationToken);
            return pending.Select(item => new GlobalSettingChange(item.Row.Id, item.Row.Key, item.Created)).ToArray();
        }, "upserting coupled settings", cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default) =>
        await ExecuteAsync(async context =>
        {
            var queryId = id;
            var queryCancellationToken = cancellationToken;
            var queryContext = context;
            var setting = await queryContext.GlobalSettings.FindAsync([queryId], queryCancellationToken);
            if (setting is null)
            {
                return false;
            }

            context.GlobalSettings.Remove(setting);
            var saveCancellationToken = cancellationToken;
            return await context.SaveChangesAsync(saveCancellationToken) > 0;
        }, $"deleting by ID {id}", cancellationToken);

    /// <inheritdoc />
    public async Task<bool> DeleteByKeyAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        ValidateKey(key);

        return await ExecuteAsync(async context =>
        {
            var queryKey = key;
            var queryCancellationToken = cancellationToken;
            var queryContext = context;
            var setting = await queryContext.GlobalSettings
                .FirstOrDefaultAsync(candidate => candidate.Key == queryKey, queryCancellationToken);
            if (setting is null)
            {
                return false;
            }

            context.GlobalSettings.Remove(setting);
            var saveCancellationToken = cancellationToken;
            return await context.SaveChangesAsync(saveCancellationToken) > 0;
        }, $"deleting by key {LoggingSanitizer.S(key)}", cancellationToken);
    }

    private async Task<TResult> ExecuteAsync<TResult>(
        Func<ConduitDbContext, Task<TResult>> operation,
        string operationName,
        CancellationToken cancellationToken,
        IDbContextFactory<ConduitDbContext>? factory = null)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await using var context = await (factory ?? _dbContextFactory).CreateDbContextAsync(cancellationToken);
        var result = await operation(context);
        stopwatch.Stop();

        if (stopwatch.ElapsedMilliseconds > SlowQueryThresholdMs)
        {
            _logger.LogWarning(
                "Slow repository operation: {OperationName} GlobalSetting took {ElapsedMs}ms",
                operationName,
                stopwatch.ElapsedMilliseconds);
        }

        return result;
    }

    private static void ValidateKey(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentException("Key cannot be null or empty", nameof(key));
        }
    }
}
