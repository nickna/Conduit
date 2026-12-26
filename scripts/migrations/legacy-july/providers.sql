-- Run inside the fenced conversion transaction. Match the July LLMClientFactory
-- spellings to ProviderTypeCatalog. Do not infer adapters from URLs or key text.
-- In particular, a Gemini API key is not a Vertex service account.
CREATE TEMP TABLE july_adapters ON COMMIT DROP AS
SELECT "Id" AS credential_id,
       CASE lower("ProviderName" COLLATE "C")
           WHEN 'openai' THEN 1
           WHEN 'groq' THEN 2
           WHEN 'replicate' THEN 3
           WHEN 'fireworks' THEN 4
           WHEN 'fireworksai' THEN 4
           WHEN 'openai-compatible' THEN 5
           WHEN 'openaicompatible' THEN 5
           WHEN 'minimax' THEN 6
           WHEN 'openrouter' THEN 13
           WHEN 'azure' THEN 15
           WHEN 'bedrock' THEN 16
           WHEN 'vertexai' THEN 17
       END AS adapter
FROM legacy."ProviderCredentials";

DO $providers$
DECLARE
    seed_max integer;
    seed_count bigint;
    quarantined bigint;
BEGIN
    IF to_regclass('pg_temp.july_import_guard') IS NULL THEN
        RAISE EXCEPTION 'Only run this module through import.sql';
    END IF;
    IF EXISTS (SELECT FROM public."Providers") OR EXISTS (SELECT FROM public."ProviderKeyCredentials") THEN
        RAISE EXCEPTION 'Provider import requires empty provider and credential tables';
    END IF;
    IF EXISTS (SELECT FROM legacy."ModelProviderMappings" m
               LEFT JOIN pg_temp.july_adapters a ON a.credential_id = m."ProviderCredentialId"
               WHERE a.adapter IS NULL) THEN
        RAISE EXCEPTION 'A mapping refers to a missing credential or an unrecognized July adapter';
    END IF;
    IF EXISTS (SELECT FROM legacy."GlobalSettings" l JOIN public."GlobalSettings" s
               ON lower(l."Key") = lower(s."Key"))
       OR EXISTS (SELECT FROM legacy."GlobalSettings" GROUP BY lower("Key") HAVING count(*) > 1) THEN
        RAISE EXCEPTION 'Global setting key collision requires manual review';
    END IF;

    -- Provider IDs, credential IDs and old mapping references stay aligned.
    -- The old IsEnabled flags remain available only in the protected archive.
    INSERT INTO public."Providers" (
        "Id", "ProviderType", "ProviderName", "BaseUrl", "Settings", "IsEnabled",
        "TrustProviderReportedCosts", "ProviderCostMarkupMultiplier", "CreatedAt", "UpdatedAt")
    SELECT c."Id", a.adapter, c."ProviderName", c."BaseUrl",
           CASE WHEN a.adapter = 15 AND nullif(c."ApiVersion", '') IS NOT NULL
                THEN jsonb_build_object('api_version', c."ApiVersion") END,
           false, false, 1, c."CreatedAt", c."UpdatedAt"
    FROM legacy."ProviderCredentials" c
    JOIN pg_temp.july_adapters a ON a.credential_id = c."Id" AND a.adapter IS NOT NULL;

    -- Preserve the original payload in the credential column only. Re-protect
    -- through Admin using the deployment's shared key ring before enabling it.
    INSERT INTO public."ProviderKeyCredentials" (
        "Id", "ProviderId", "ProviderAccountGroup", "ApiKey", "IsPrimary", "IsEnabled", "CreatedAt", "UpdatedAt")
    SELECT c."Id", p."Id", 0, c."ApiKey", false, false, c."CreatedAt", c."UpdatedAt"
    FROM legacy."ProviderCredentials" c JOIN public."Providers" p USING ("Id");

    -- The release seeds its own global settings. Merge by key and leave the
    -- seeded rows intact. Allocate IDs explicitly for transactional retries.
    SELECT coalesce(max("Id"), 0), count(*) INTO seed_max, seed_count FROM public."GlobalSettings";
    INSERT INTO public."GlobalSettings" ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
    SELECT seed_max + row_number() OVER (ORDER BY "Id"), "Key", "Value", "Description", "CreatedAt", "UpdatedAt"
    FROM legacy."GlobalSettings";

    IF (SELECT count(*) FROM public."GlobalSettings") <> seed_count + (SELECT count(*) FROM legacy."GlobalSettings")
       OR EXISTS (SELECT FROM legacy."GlobalSettings" l LEFT JOIN public."GlobalSettings" s USING ("Key")
                  WHERE s."Id" IS NULL OR (s."Value", s."Description", s."CreatedAt", s."UpdatedAt")
                  IS DISTINCT FROM (l."Value", l."Description", l."CreatedAt", l."UpdatedAt")) THEN
        RAISE EXCEPTION 'Global settings did not reconcile';
    END IF;

    SELECT count(*) INTO quarantined FROM pg_temp.july_adapters WHERE adapter IS NULL;
    IF (SELECT count(*) FROM public."Providers") + quarantined <> (SELECT count(*) FROM legacy."ProviderCredentials")
       OR (SELECT count(*) FROM public."ProviderKeyCredentials") <> (SELECT count(*) FROM public."Providers")
       OR EXISTS (
           SELECT FROM legacy."ProviderCredentials" c
           JOIN pg_temp.july_adapters a ON a.credential_id = c."Id"
           LEFT JOIN public."Providers" p ON p."Id" = c."Id"
           LEFT JOIN public."ProviderKeyCredentials" k ON k."Id" = c."Id"
           WHERE a.adapter IS NOT NULL AND (
               (p."ProviderName", p."ProviderType", p."BaseUrl", p."CreatedAt", p."UpdatedAt")
                   IS DISTINCT FROM (c."ProviderName", a.adapter, c."BaseUrl", c."CreatedAt", c."UpdatedAt")
               OR (k."ProviderId", k."ApiKey", k."CreatedAt", k."UpdatedAt")
                   IS DISTINCT FROM (c."Id", c."ApiKey", c."CreatedAt", c."UpdatedAt")
               OR p."Settings"->>'api_version' IS DISTINCT FROM
                  CASE WHEN a.adapter = 15 THEN nullif(c."ApiVersion", '') END
               OR p."IsEnabled" OR p."TrustProviderReportedCosts" OR p."ProviderCostMarkupMultiplier" <> 1
               OR k."IsEnabled" OR k."IsPrimary" OR k."ProviderAccountGroup" <> 0
               OR k."BaseUrl" IS NOT NULL OR k."SecretSettings" IS NOT NULL
           )) THEN
        RAISE EXCEPTION 'Staged provider and credential fields did not reconcile';
    END IF;

    -- No current entity corresponds to the old health tables. Retain them
    -- with their original timestamps and diagnostic fields in the archive.
    RAISE NOTICE 'Archive only: % unused credentials without an adapter, % health configurations, % health records',
        quarantined, (SELECT count(*) FROM legacy."ProviderHealthConfigurations"),
        (SELECT count(*) FROM legacy."ProviderHealthRecords");
EXCEPTION WHEN integrity_constraint_violation OR data_exception THEN
    RAISE EXCEPTION 'Provider or global setting data is incompatible with the release schema';
END
$providers$;
