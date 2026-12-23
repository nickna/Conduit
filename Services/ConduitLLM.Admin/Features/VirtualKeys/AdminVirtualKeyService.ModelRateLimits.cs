using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs.VirtualKey;
using ConduitLLM.Configuration.Repositories;

using Microsoft.EntityFrameworkCore;

namespace ConduitLLM.Admin.Services;

public partial class AdminVirtualKeyService
{
    /// <inheritdoc />
    public override async Task<CreateVirtualKeyResponseDto> GenerateVirtualKeyAsync(CreateVirtualKeyRequestDto request)
    {
        await PrepareModelRateLimitsAsync(request.ModelRateLimits);
        return await base.GenerateVirtualKeyAsync(request);
    }

    /// <inheritdoc />
    public override async Task<bool> UpdateVirtualKeyAsync(int id, UpdateVirtualKeyRequestDto request)
    {
        await PrepareModelRateLimitsAsync(request.ModelRateLimits);
        return await base.UpdateVirtualKeyAsync(id, request);
    }

    private async Task<Dictionary<string, ModelRateLimitDto>?> PrepareModelRateLimitsAsync(
        Dictionary<string, ModelRateLimitDto>? limits, ConduitDbContext? guardedContext = null,
        CancellationToken cancellationToken = default, Dictionary<string, ModelRateLimitDto>? current = null,
        JsonElement? patch = null)
    {
        if (limits is null || limits.Count == 0)
        {
            return patch is null ? limits : current;
        }

        // Normalize the input and stored names together in the same transaction as a guarded PATCH.
        // Keep '*' on prefix keys so an exact rule and a prefix with the same stem are distinct.
        var patterns = patch is not null && current is not null
            ? limits.Keys.Union(current.Keys, StringComparer.Ordinal).ToArray()
            : limits.Keys.ToArray();
        if (patterns.Any(pattern => pattern.Contains('\0')))
        {
            throw new ArgumentException("A per-model rate limit alias cannot contain a null character.");
        }

        await using var ownContext = guardedContext is null
            ? await _dbContextFactory.CreateDbContextAsync(cancellationToken) : null;
        var context = guardedContext ?? ownContext!;
        var normalized = await ModelAliasKeyReader.GetKeysAsync(context, patterns, cancellationToken);
        var keys = patterns.Zip(normalized).ToDictionary(pair => pair.First, pair => pair.Second, StringComparer.Ordinal);
        if (patch is { } changes)
        {
            limits = MergeModelRateLimits(current ?? [], limits, changes, keys);
        }

        if (limits.Count == 0)
        {
            return limits;
        }

        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (pattern, rule) in limits)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                throw new ArgumentException("A per-model rate limit was configured against an empty model alias.");
            }
            if (pattern == "*")
            {
                throw new ArgumentException(
                    "A per-model rate limit of '*' would match every model. Set the ceiling on the key instead.");
            }
            if (rule is null || (rule.Rpm is not > 0 && rule.Tpm is not > 0))
            {
                throw new ArgumentException(
                    $"The per-model rate limit for '{pattern}' sets neither a requests-per-minute nor a tokens-per-minute ceiling.");
            }
            if (!unique.Add(keys[pattern]))
            {
                throw new ArgumentException($"Duplicate per-model rate limit for '{pattern}'. Use one rule per alias or prefix.");
            }
        }

        var aliases = await GetConfiguredAliasKeysAsync(context, unique.ToArray(), cancellationToken);
        foreach (var pattern in limits.Keys)
        {
            var key = keys[pattern];
            if (key.EndsWith('*'))
            {
                var prefix = key[..^1];
                if (!aliases.Any(alias => alias.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    throw new ArgumentException(
                        $"No configured model alias starts with '{pattern[..^1]}', so the per-model rate limit '{pattern}' would never apply.");
                }
            }
            else if (!aliases.Contains(key))
            {
                throw new ArgumentException(
                    $"'{pattern}' is not a configured model alias, so the per-model rate limit for it would never apply.");
            }
        }

        return limits;
    }

    private static async Task<HashSet<string>> GetConfiguredAliasKeysAsync(
        ConduitDbContext context, string[] patterns, CancellationToken cancellationToken)
    {
        var mappings = context.ModelProviderMappings.AsNoTracking();
        if (!context.Database.IsNpgsql())
        {
            // SQLite's generated upper() column only handles ASCII.
            var aliases = await mappings.Select(m => m.ModelAlias).ToArrayAsync(cancellationToken);
            return (await ModelAliasKeyReader.GetKeysAsync(context, aliases, cancellationToken))
                .ToHashSet(StringComparer.Ordinal);
        }

        var keys = mappings.Select(m => EF.Property<string>(m, "ModelAliasKey"));
        if (!patterns.Any(pattern => pattern.EndsWith('*')))
        {
            keys = keys.Where(key => patterns.Contains(key));
        }
        return await keys.Distinct().ToHashSetAsync(StringComparer.Ordinal, cancellationToken);
    }

    private static Dictionary<string, ModelRateLimitDto> MergeModelRateLimits(
        Dictionary<string, ModelRateLimitDto> current, Dictionary<string, ModelRateLimitDto> incoming,
        JsonElement patch, Dictionary<string, string> keys)
    {
        var stored = current.Keys.ToLookup(name => keys[name], StringComparer.Ordinal);
        var result = new Dictionary<string, ModelRateLimitDto>(current, StringComparer.Ordinal);
        var touched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in patch.EnumerateObject())
        {
            var key = keys[change.Name];
            var matches = stored[key];
            var count = matches.Count();
            // Legacy collisions can be repaired by deleting one or more exact stored spellings.
            // Resolve all names against the original snapshot so member order never picks a winner.
            if (count > 1 && !current.ContainsKey(change.Name))
            {
                throw new ArgumentException($"Ambiguous per-model rate limit '{change.Name}'. Use the exact stored spelling.");
            }
            if (!touched.Add(count > 1 ? change.Name : key))
            {
                throw new ArgumentException($"Duplicate per-model rate limit for '{change.Name}'. Use one rule per alias or prefix.");
            }

            var target = count == 1 ? matches.Single() : change.Name;
            if (change.Value.ValueKind == JsonValueKind.Null)
            {
                result.Remove(target);
                continue;
            }

            var supplied = incoming[change.Name] ??
                throw new ArgumentException($"Duplicate per-model rate limit for '{change.Name}'.");
            if (!current.TryGetValue(target, out var previous) || previous is null)
            {
                result[target] = supplied;
                continue;
            }

            var merged = new ModelRateLimitDto { Rpm = previous.Rpm, Tpm = previous.Tpm };
            foreach (var field in change.Value.EnumerateObject())
            {
                if (field.Name.Equals(nameof(ModelRateLimitDto.Rpm), StringComparison.OrdinalIgnoreCase))
                    merged.Rpm = supplied.Rpm;
                if (field.Name.Equals(nameof(ModelRateLimitDto.Tpm), StringComparison.OrdinalIgnoreCase))
                    merged.Tpm = supplied.Tpm;
            }
            result[target] = merged;
        }
        return result;
    }
}
