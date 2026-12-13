using ConduitLLM.Configuration.Data;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.Configuration.Repositories;

/// <summary>
/// EF Core reference implementation of provider-credential persistence.
/// </summary>
public sealed class ProviderKeyCredentialRepository :
    IProviderKeyCredentialRepository, IProviderPrimaryKeyStore, IProviderApiKeySnapshotReader
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;
    private const int SlowQueryThresholdMs = 500;

    private readonly IDbContextFactory<ConduitDbContext> _dbContextFactory;
    private readonly ILogger<ProviderKeyCredentialRepository> _logger;

    internal IDbContextFactory<ConduitDbContext> ContextFactory => _dbContextFactory;

    public ProviderKeyCredentialRepository(
        IDbContextFactory<ConduitDbContext> dbContextFactory,
        ILogger<ProviderKeyCredentialRepository> logger)
    {
        _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<(List<ProviderKeyCredential> Items, int TotalCount)> GetPaginatedAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        (page, pageSize) = NormalizePagination(page, pageSize);
        return await ExecuteAsync(async context =>
        {
            var query = context.ProviderKeyCredentials
                .AsNoTracking()
                .Include(credential => credential.Provider);
            var totalCount = await query.CountAsync(cancellationToken);
            var items = await query
                .OrderBy(credential => credential.ProviderId)
                .ThenByDescending(credential => credential.IsPrimary)
                .ThenBy(credential => credential.ProviderAccountGroup)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);
            return (items, totalCount);
        }, $"getting paginated credentials (page {page}, size {pageSize})", cancellationToken);
    }

    /// <inheritdoc />
    public async Task<(List<ProviderKeyCredential> Items, int TotalCount)> GetByProviderIdPaginatedAsync(
        int providerId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = NormalizePagination(pageNumber, pageSize);
        return await ExecuteAsync(async context =>
        {
            var query = context.ProviderKeyCredentials
                .AsNoTracking()
                .Include(credential => credential.Provider)
                .Where(credential => credential.ProviderId == providerId);
            var totalCount = await query.CountAsync(cancellationToken);
            var items = await query
                .OrderByDescending(credential => credential.IsPrimary)
                .ThenBy(credential => credential.ProviderAccountGroup)
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);
            return (items, totalCount);
        }, $"getting paginated credentials for provider {providerId}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<List<string>> GetApiKeysForComparisonAsync(
        int providerId, int? exceptKeyId, CancellationToken cancellationToken = default) =>
        ExecuteAsync(context => context.ProviderKeyCredentials
            .Where(key => key.ProviderId == providerId && key.Id != exceptKeyId && key.ApiKey != null)
            .Select(key => key.ApiKey!)
            .ToListAsync(cancellationToken),
            $"reading API keys for provider {providerId}", cancellationToken);

    /// <inheritdoc />
    public async Task<ProviderKeyCredential?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(
            context => context.ProviderKeyCredentials
                .AsNoTracking()
                .Include(credential => credential.Provider)
                .FirstOrDefaultAsync(credential => credential.Id == id, cancellationToken),
            $"getting credential by ID {id}",
            cancellationToken);

    /// <inheritdoc />
    public async Task<int> CreateAsync(
        ProviderKeyCredential credential,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credential);

        var submittedId = credential.Id;
        var requestedPrimary = credential.IsPrimary;
        var submittedCreatedAt = credential.CreatedAt;
        return await ExecuteAsync(context => context.ExecuteInTransactionAsync(async ct =>
        {
            context.ChangeTracker.Clear();
            // A rolled-back insert can leave both the generated ID and an automatic
            // promotion on the entity. Re-evaluate the caller's intent under the lock.
            credential.Id = submittedId;
            credential.IsPrimary = requestedPrimary;
            await LockProviderAsync(context, credential.ProviderId, ct);
            var now = DateTime.UtcNow;
            credential.CreatedAt = submittedCreatedAt == default ? now : submittedCreatedAt;
            credential.UpdatedAt = now;

            if (credential.IsEnabled && credential.IsPrimary)
            {
                await DemotePrimaryAsync(context, credential.ProviderId, credential.Id, now, ct);
            }
            else if (credential.IsEnabled)
            {
                var enabledKeysCount = await context.ProviderKeyCredentials.CountAsync(
                    candidate => candidate.ProviderId == credential.ProviderId && candidate.IsEnabled,
                    ct);
                if (enabledKeysCount == 0)
                {
                    credential.IsPrimary = true;
                    _logger.LogInformation(
                        "Automatically setting key as primary since it is the only enabled key for provider {ProviderId}",
                        credential.ProviderId);
                }
            }

            context.ProviderKeyCredentials.Add(credential);
            await context.SaveChangesAsync(ct);
            _logger.LogInformation(
                "Created key credential {KeyId} for provider {ProviderId} (IsPrimary: {IsPrimary})",
                credential.Id,
                credential.ProviderId,
                credential.IsPrimary);
            return credential.Id;
        }, cancellationToken), $"creating credential for provider {credential.ProviderId}", cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> UpdateAsync(
        ProviderKeyCredential credential,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credential);

        return await ExecuteAsync(context => context.ExecuteInTransactionAsync(async ct =>
        {
            context.ChangeTracker.Clear();
            await LockCredentialOwnerAsync(context, credential.Id, ct);
            var existing = await context.ProviderKeyCredentials
                .FirstOrDefaultAsync(candidate => candidate.Id == credential.Id, ct);
            if (existing is null || (credential.ProviderId != 0 && credential.ProviderId != existing.ProviderId))
            {
                return false;
            }

            var wasEnabled = existing.IsEnabled;
            var now = DateTime.UtcNow;
            if (credential.IsPrimary && credential.IsEnabled)
            {
                // The unique primary index is immediate. Release the old slot before
                // writing the complete patch, and roll both writes back on any failure.
                await DemotePrimaryAsync(context, existing.ProviderId, existing.Id, now, ct);
            }
            existing.ProviderAccountGroup = credential.ProviderAccountGroup;
            existing.ApiKey = credential.ApiKey;
            existing.BaseUrl = credential.BaseUrl;
            existing.SecretSettings = credential.SecretSettings;
            existing.KeyName = credential.KeyName;
            existing.IsPrimary = credential.IsPrimary;
            existing.IsEnabled = credential.IsEnabled;
            existing.UpdatedAt = now;

            if (!wasEnabled && credential.IsEnabled && !credential.IsPrimary)
            {
                var enabledKeysCount = await context.ProviderKeyCredentials.CountAsync(
                    candidate => candidate.ProviderId == existing.ProviderId &&
                        candidate.IsEnabled &&
                        candidate.Id != existing.Id,
                    ct);
                if (enabledKeysCount == 0)
                {
                    existing.IsPrimary = true;
                    _logger.LogInformation(
                        "Automatically setting key {KeyId} as primary since it is the only enabled key for provider {ProviderId}",
                        existing.Id,
                        existing.ProviderId);
                }
            }

            await context.SaveChangesAsync(ct);
            credential.ProviderId = existing.ProviderId;
            credential.IsPrimary = existing.IsPrimary;
            credential.UpdatedAt = existing.UpdatedAt;
            _logger.LogInformation(
                "Updated key credential {KeyId} for provider {ProviderId} (IsPrimary: {IsPrimary})",
                existing.Id,
                existing.ProviderId,
                existing.IsPrimary);
            return true;
        }, cancellationToken), $"updating credential ID {credential.Id}", cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(
        int id,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(context => context.ExecuteInTransactionAsync(async ct =>
        {
            context.ChangeTracker.Clear();
            await LockCredentialOwnerAsync(context, id, ct);
            var credential = await context.ProviderKeyCredentials
                .FirstOrDefaultAsync(candidate => candidate.Id == id, ct);
            if (credential is null)
            {
                return false;
            }

            context.ProviderKeyCredentials.Remove(credential);
            await context.SaveChangesAsync(ct);
            _logger.LogInformation(
                "Deleted key credential {KeyId} for provider {ProviderId}",
                id,
                credential.ProviderId);
            return true;
        }, cancellationToken), $"deleting credential ID {id}", cancellationToken);

    /// <inheritdoc />
    public async Task<ProviderKeyCredential?> GetPrimaryKeyAsync(
        int providerId,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(
            context => context.ProviderKeyCredentials
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    credential => credential.ProviderId == providerId &&
                        credential.IsPrimary &&
                        credential.IsEnabled,
                    cancellationToken),
            $"getting primary credential for provider {providerId}",
            cancellationToken);

    /// <inheritdoc />
    public async Task<List<ProviderKeyCredential>> GetEnabledKeysByProviderIdAsync(
        int providerId,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(
            context => context.ProviderKeyCredentials
                .AsNoTracking()
                .Where(credential => credential.ProviderId == providerId && credential.IsEnabled)
                .OrderByDescending(credential => credential.IsPrimary)
                .ThenBy(credential => credential.ProviderAccountGroup)
                .ToListAsync(cancellationToken),
            $"getting enabled credentials for provider {providerId}",
            cancellationToken);

    /// <inheritdoc />
    public async Task<bool> SetPrimaryKeyAsync(
        int providerId,
        int keyId,
        CancellationToken cancellationToken = default) =>
        await SetPrimaryWithPreviousAsync(providerId, keyId, cancellationToken) is not null;

    /// <inheritdoc />
    public async Task<int?> SetPrimaryWithPreviousAsync(
        int providerId,
        int keyId,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync<int?>(
            context => context.ExecuteInTransactionAsync(async transactionCancellationToken =>
            {
                context.ChangeTracker.Clear();
                await LockProviderAsync(context, providerId, transactionCancellationToken);
                var newPrimary = await context.ProviderKeyCredentials.FirstOrDefaultAsync(
                    credential => credential.Id == keyId && credential.ProviderId == providerId,
                    transactionCancellationToken);
                if (newPrimary is null)
                {
                    return (int?)null;
                }

                if (!newPrimary.IsEnabled)
                    throw new InvalidOperationException("Cannot set a disabled key as primary");
                if (newPrimary.IsPrimary)
                    return keyId;

                var now = DateTime.UtcNow;
                var previous = await DemotePrimaryAsync(context, providerId, keyId, now, transactionCancellationToken);

                newPrimary.IsPrimary = true;
                newPrimary.UpdatedAt = now;
                await context.SaveChangesAsync(transactionCancellationToken);
                _logger.LogInformation(
                    "Set key {KeyId} as primary for provider {ProviderId}",
                    keyId,
                    providerId);
                return previous;
            }, cancellationToken),
            $"setting primary credential {keyId} for provider {providerId}",
            cancellationToken);

    // Use the same provider-row lock as typed Npgsql for every credential write.
    // Take it before reading primary or enabled state and hold it until commit.
    private static async Task LockProviderAsync(ConduitDbContext context, int providerId, CancellationToken ct)
    {
        if (context.Database.IsNpgsql())
            await context.Database.ExecuteSqlAsync(
                $"""SELECT 1 FROM "Providers" WHERE "Id" = {providerId} FOR UPDATE""", ct);
    }

    private static async Task LockCredentialOwnerAsync(ConduitDbContext context, int keyId, CancellationToken ct)
    {
        if (context.Database.IsNpgsql())
            await context.Database.ExecuteSqlAsync($"""
                SELECT 1 FROM "Providers"
                WHERE "Id" = (SELECT "ProviderId" FROM "ProviderKeyCredentials" WHERE "Id" = {keyId})
                FOR UPDATE
                """, ct);
    }

    private static async Task<int> DemotePrimaryAsync(ConduitDbContext context, int providerId, int targetId,
        DateTime now, CancellationToken cancellationToken)
    {
        var previous = await context.ProviderKeyCredentials.FirstOrDefaultAsync(
            key => key.ProviderId == providerId && key.IsPrimary && key.Id != targetId, cancellationToken);
        if (previous is null)
            return 0;
        previous.IsPrimary = false;
        previous.UpdatedAt = now;
        await context.SaveChangesAsync(cancellationToken);
        return previous.Id;
    }

    /// <inheritdoc />
    public async Task<bool> HasKeyCredentialsAsync(
        int providerId,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(
            context => context.ProviderKeyCredentials.AnyAsync(
                credential => credential.ProviderId == providerId,
                cancellationToken),
            $"checking credentials for provider {providerId}",
            cancellationToken);

    /// <inheritdoc />
    public async Task<int> CountByProviderIdAsync(
        int providerId,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(
            context => context.ProviderKeyCredentials.CountAsync(
                credential => credential.ProviderId == providerId,
                cancellationToken),
            $"counting credentials for provider {providerId}",
            cancellationToken);

    private static (int Page, int PageSize) NormalizePagination(int page, int pageSize)
    {
        if (page < 1)
        {
            page = 1;
        }

        if (pageSize < 1)
        {
            pageSize = DefaultPageSize;
        }

        return (page, Math.Min(pageSize, MaxPageSize));
    }

    private async Task<TResult> ExecuteAsync<TResult>(
        Func<ConduitDbContext, Task<TResult>> operation,
        string operationName,
        CancellationToken cancellationToken)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await using var context = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var result = await operation(context);
        stopwatch.Stop();

        if (stopwatch.ElapsedMilliseconds > SlowQueryThresholdMs)
        {
            _logger.LogWarning(
                "Slow repository operation: {OperationName} ProviderKeyCredential took {ElapsedMs}ms",
                operationName,
                stopwatch.ElapsedMilliseconds);
        }

        return result;
    }
}
