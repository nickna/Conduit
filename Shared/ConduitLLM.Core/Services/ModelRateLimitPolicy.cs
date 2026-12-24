using System.Data.Common;
using System.Text;
using System.Text.Json;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Core.Services
{
    /// <summary>
    /// Per-model ceilings for one alias or alias prefix.
    /// </summary>
    public sealed class ModelRateLimitRule
    {
        public int? Rpm { get; set; }
        public int? Tpm { get; set; }

        public bool IsEmpty => Rpm is not > 0 && Tpm is not > 0;
    }

    /// <summary>The winning ceilings and the full routing alias key to charge, even for a prefix.</summary>
    public sealed record ModelRateLimitMatch(string AliasKey, int? Rpm, int? Tpm);

    /// <summary>
    /// Resolves a virtual key's per-model rate limit overrides for the alias a request names.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Matching is against the <b>alias the caller sends</b>, not the provider's model id: the
    /// alias is what a caller can control and therefore what an operator is limiting.
    /// </para>
    /// <para>
    /// Precedence is exact alias, then the longest matching prefix rule, then nothing. Longest
    /// prefix rather than first match so that <c>gpt-5-mini*</c> beats <c>gpt-5*</c> regardless
    /// of the order the rules happen to be serialised in.
    /// </para>
    /// </remarks>
    public static class ModelRateLimitPolicy
    {
        private static readonly CoreInternalJsonContext JsonContext = new(new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        /// <summary>
        /// Parses the stored override document. Returns null for absent or malformed JSON — a
        /// bad document must not fail requests, it just means no per-model overrides apply.
        /// </summary>
        public static IReadOnlyDictionary<string, ModelRateLimitRule>? Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                var parsed = JsonSerializer.Deserialize(json, JsonContext.DictionaryStringModelRateLimitRule);
                return parsed is { Count: > 0 } ? parsed : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// Finds the rule governing <paramref name="modelAlias"/>, or null when none applies —
        /// including when the alias is unknown, in which case only the key and group ceilings do.
        /// </summary>
        public static async ValueTask<ModelRateLimitMatch?> ResolveAsync(
            IReadOnlyDictionary<string, ModelRateLimitRule>? rules,
            string? modelAlias,
            IModelAliasKeyReader aliasKeys,
            CancellationToken cancellationToken = default)
        {
            if (rules is null || rules.Count == 0 || string.IsNullOrEmpty(modelAlias) || modelAlias.Contains('\0'))
            {
                return null;
            }

            string[] names = [modelAlias, .. rules.Keys];
            var keys = await GetAliasKeysAsync(names, aliasKeys, cancellationToken);
            var aliasKey = keys[0];
            var bestLength = -1;
            int? rpm = null, tpm = null;

            for (var i = 1; i < keys.Length; i++)
            {
                var pattern = keys[i];
                var rule = rules[names[i]];
                if (rule is null || rule.IsEmpty)
                {
                    continue;
                }

                var length = MatchLength(pattern, aliasKey);
                if (length < 0 || length < bestLength)
                {
                    continue;
                }

                // Equal specificity means equivalent legacy patterns. JSONB ordering must
                // never decide which ceiling applies or discard a limit on the other dimension.
                if (length > bestLength)
                {
                    bestLength = length;
                    rpm = tpm = null;
                }
                rpm = Stricter(rpm, rule.Rpm);
                tpm = Stricter(tpm, rule.Tpm);
            }

            return bestLength < 0 ? null : new ModelRateLimitMatch(aliasKey, rpm, tpm);
        }

        private static int MatchLength(string pattern, string aliasKey)
        {
            if (!pattern.EndsWith('*'))
            {
                return pattern == aliasKey ? int.MaxValue : -1;
            }

            var prefix = pattern.AsSpan(..^1);
            return !prefix.IsEmpty && aliasKey.AsSpan().StartsWith(prefix, StringComparison.Ordinal)
                ? prefix.Length : -1;
        }

        private static async ValueTask<string[]> GetAliasKeysAsync(string[] names, IModelAliasKeyReader reader,
            CancellationToken cancellationToken)
        {
            // Only ASCII is guaranteed to uppercase identically in .NET and PostgreSQL ICU.
            if (Array.TrueForAll(names, name => Ascii.IsValid(name)))
            {
                return Array.ConvertAll(names, name => name.ToUpperInvariant());
            }

            try
            {
                return await reader.GetKeysAsync(names, cancellationToken);
            }
            catch (Exception ex) when (ex is DbException or TimeoutException && !cancellationToken.IsCancellationRequested)
            {
                // A fallback comparison could admit a request against the wrong ceiling.
                throw new ServiceUnavailableException("The model alias could not be resolved for rate limiting.", ex);
            }
        }

        private static int? Stricter(int? current, int? candidate) =>
            candidate is > 0 && (current is null || candidate < current) ? candidate : current;
    }
}
