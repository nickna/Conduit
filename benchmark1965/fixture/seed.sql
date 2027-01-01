\set ON_ERROR_STOP 1
-- Use only on an isolated disposable database after the standalone migrator.
-- Supply -v key_hash=<lowercase SHA-256 hex of the UTF-8 disposable key>.
-- No raw virtual key reaches PostgreSQL. The provider bearer is a public stub literal.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '15s';
DO $guard$
BEGIN
    IF (SELECT max("MigrationId") FROM "__EFMigrationsHistory") IS DISTINCT FROM
       '20261224000000_AddFundingAndPostingExport' THEN
        RAISE EXCEPTION 'Unexpected schema, run this revision of the standalone migrator on a fresh database';
    END IF;
    IF EXISTS (SELECT FROM "Providers") OR EXISTS (SELECT FROM "VirtualKeys")
       OR EXISTS (SELECT FROM "VirtualKeyGroups") OR EXISTS (SELECT FROM "ModelProviderMappings") THEN
        RAISE EXCEPTION 'Refusing to seed an in-use database';
    END IF;
END;
$guard$;

INSERT INTO "MediaRetentionPolicies" (
    "Id", "Name", "Description", "PositiveBalanceRetentionDays",
    "ZeroBalanceRetentionDays", "NegativeBalanceRetentionDays",
    "SoftDeleteGracePeriodDays", "RespectRecentAccess",
    "RecentAccessWindowDays", "IsDefault", "MaxStorageSizeBytes",
    "MaxFileCount", "QuotaExceededBehavior", "CreatedAt", "UpdatedAt", "IsActive")
VALUES (196510, 'Gateway benchmark 1965', 'Isolated benchmark fixture',
    60, 14, 3, 7, true, 7, false, 1048576, 1, 0, now(), now(), true);

INSERT INTO "VirtualKeyGroups" (
    "ExternalGroupId", "GroupName", "Balance", "LifetimeCreditsAdded",
    "LifetimeSpent", "MediaRetentionPolicyId", "CreatedAt", "UpdatedAt")
VALUES ('bench-1965', 'Gateway benchmark 1965', 100, 100, 0, 196510, now(), now())
RETURNING "Id" AS group_id
\gset

-- A bad or absent hash fails before commit, including zero-row \gset.
INSERT INTO "VirtualKeys" (
    "KeyName", "KeyHash", "Description", "IsEnabled", "VirtualKeyGroupId",
    "RateLimitRpm", "RateLimitRpd", "CreatedAt", "UpdatedAt")
SELECT 'Gateway benchmark 1965', :'key_hash', 'Disposable synthetic chat only', true, :group_id,
       1000000, 1000000, now(), now()
WHERE :'key_hash' ~ '^[a-f0-9]{64}$'
RETURNING "Id" AS key_id
\gset

-- Match NativeParityFixture.UpsertModelRoutingAsync with isolated positive IDs.
INSERT INTO "Providers" (
    "Id", "ProviderType", "ProviderName", "BaseUrl", "Settings", "IsEnabled",
    "TrustProviderReportedCosts", "ProviderCostMarkupMultiplier", "CreatedAt", "UpdatedAt")
VALUES (196501, 1, 'Native AOT parity provider', 'http://provider:8080', '{"region":"native"}'::jsonb,
    true, true, 1.125, now(), now());

INSERT INTO "ProviderKeyCredentials" (
    "Id", "ProviderId", "ProviderAccountGroup", "ApiKey", "BaseUrl",
    "SecretSettings", "KeyName", "IsPrimary", "IsEnabled", "CreatedAt", "UpdatedAt")
VALUES (196509, 196501, 0, 'native-provider-key', 'http://provider:8080',
    NULL, 'Native AOT parity credential', true, true, now(), now());

INSERT INTO "ModelAuthors" ("Id", "Name", "Description", "WebsiteUrl")
VALUES (196502, 'Native AOT parity author', 'Native process fixture', NULL);

INSERT INTO "ModelSeries" (
    "Id", "AuthorId", "Name", "Description", "TokenizerType", "Parameters")
VALUES (196503, 196502, 'Native AOT parity series', NULL, 0, '{"temperature":{}}');

INSERT INTO "Models" (
    "Id", "Name", "Version", "Description", "ModelCardUrl", "ModelSeriesId",
    "SupportsVision", "SupportsImageGeneration", "SupportsVideoGeneration",
    "SupportsEmbeddings", "SupportsSpeechToText", "SupportsTextToSpeech",
    "SupportsRerank", "SupportsChat", "SupportsFunctionCalling", "SupportsStreaming",
    "InputModalities", "OutputModalities", "CapabilitySource",
    "CapabilitiesLastVerifiedAt", "TokenizerType", "MaxInputTokens", "MaxOutputTokens",
    "IsActive", "Parameters", "CreatedAt", "UpdatedAt")
VALUES (196504, 'Native AOT parity model', 'v1', 'Native process routing fixture', NULL, 196503,
    true, true, false, false, false, false, false, true, true, true,
    '["text","image"]'::jsonb, '["text","image"]'::jsonb, 2, now(), 0, 64000, 8192,
    true, NULL, now(), now());

INSERT INTO "ModelCosts" (
    "Id", "CostName", "PricingModel", "PricingConfiguration",
    "InputCostPerMillionTokens", "OutputCostPerMillionTokens",
    "EmbeddingCostPerMillionTokens", "CreatedAt", "UpdatedAt", "ModelType",
    "IsActive", "EffectiveDate", "ExpiryDate", "Description", "Priority",
    "BatchProcessingMultiplier", "SupportsBatchProcessing",
    "CachedInputCostPerMillionTokens", "CachedInputWriteCostPerMillionTokens",
    "CostPerSearchUnit", "AudioCostPerMinute", "AudioCostPerThousandCharacters",
    "ReasoningCostPerMillionTokens")
VALUES (196505, 'Native AOT parity cost', 0, NULL, 2.5, 10, NULL,
    now(), now(), 'chat', true, now(), NULL, NULL, 0, 0.5, true,
    0.25, NULL, NULL, NULL, NULL, NULL);

INSERT INTO "ModelIdentifiers" (
    "Id", "ModelId", "IsEnabled", "MaxInputTokens", "MaxOutputTokens",
    "InputModalities", "OutputModalities", "OperationalCapabilities",
    "CapabilitySource", "CapabilitiesLastVerifiedAt", "ProviderVariation",
    "QualityScore", "SpeedScore", "Identifier", "Provider", "ModelCostId",
    "IsPrimary", "Metadata")
VALUES (196506, 196504, true, 32000, 4096, '["text","image"]'::jsonb,
    '["text","image"]'::jsonb, '{"supports_json_schema":true}'::jsonb, 2, now(),
    NULL, 0.95, 1.5, 'native-aot-provider-model', 1, 196505, true, NULL);

INSERT INTO "ModelProviderMappings" (
    "Id", "ModelAlias", "ProviderModelId", "ProviderId", "IsEnabled",
    "RoutingPriority", "RoutingWeight", "ProviderOptions", "CreatedAt", "UpdatedAt",
    "ModelProviderTypeAssociationId")
VALUES (196507, 'native-aot-model', 'native-aot-provider-model', 196501, true,
    10, 1.25, '{"route":"fallback"}', now(), now(), 196506);

INSERT INTO "ModelRoutePolicies" (
    "Id", "ModelAlias", "Strategy", "CostWeight", "SpeedWeight", "QualityWeight",
    "CacheAffinityEnabled", "AffinityTtlSeconds", "MaxAffinityScorePenalty",
    "IsEnabled", "CreatedAt", "UpdatedAt")
VALUES (196508, 'native-aot-model', 'Balanced', 0.5, 0.3, 0.2, true, 900, 0.075,
    true, now(), now());

COMMIT;
SELECT json_build_object('group_id', :group_id, 'key_id', :key_id,
    'alias', 'native-aot-model', 'initial_balance', '100.00000000', 'per_call', '0.00007500');
