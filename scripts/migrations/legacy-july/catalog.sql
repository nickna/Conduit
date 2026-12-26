-- Run after providers.sql in the same fenced transaction. July had neither
-- canonical model records nor author/series identities. Keep each destination
-- separate until the operator reviews it against the provider catalog.
DO $catalog$
DECLARE
    expected bigint;
BEGIN
    IF to_regclass('pg_temp.july_import_guard') IS NULL THEN
        RAISE EXCEPTION 'Only run this module through import.sql';
    END IF;
    IF EXISTS (SELECT FROM public."ModelAuthors") OR EXISTS (SELECT FROM public."ModelSeries")
       OR EXISTS (SELECT FROM public."Models") OR EXISTS (SELECT FROM public."ModelIdentifiers")
       OR EXISTS (SELECT FROM public."ModelProviderMappings") OR EXISTS (SELECT FROM public."ModelCosts")
       OR EXISTS (SELECT FROM legacy."ModelCosts") THEN
        RAISE EXCEPTION 'Catalog import requires empty target tables and no legacy prices';
    END IF;

    -- The July archive remains authoritative for enable flags. Do not infer
    -- tokenizer, pricing, default routes or unsupported audio options.
    IF EXISTS (
        SELECT FROM legacy."ModelProviderMappings" m
        LEFT JOIN public."Providers" p ON p."Id" = m."ProviderCredentialId"
        WHERE p."Id" IS NULL OR p."IsEnabled" OR m."Id" <= 0
           OR m."ModelAlias" !~ '^[^[:space:]](.*[^[:space:]])?$'
           OR m."ProviderModelName" !~ '^[^[:space:]](.*[^[:space:]])?$'
           OR m."MaxContextTokens" < 1024
           OR coalesce(lower(m."TokenizerType"), '') NOT IN ('', 'none')
           OR m."IsDefault" OR m."DefaultCapabilityType" IS NOT NULL
           OR m."SupportsRealtimeAudio" OR m."SupportedVoices" IS NOT NULL
           OR m."SupportedLanguages" IS NOT NULL OR m."SupportedFormats" IS NOT NULL
    ) THEN
        RAISE EXCEPTION 'Legacy model destination, tokenizer or unsupported capability requires review';
    END IF;

    -- Match the EF alias key and reject ambiguous identifier lookups, including
    -- aliases that would disagree about a canonical model across providers.
    IF EXISTS (SELECT FROM legacy."ModelProviderMappings"
               GROUP BY upper("ModelAlias" COLLATE "und-x-icu") COLLATE "C" HAVING count(*) > 1)
       OR EXISTS (
           SELECT FROM legacy."ModelProviderMappings" m
           JOIN public."Providers" p ON p."Id" = m."ProviderCredentialId"
           GROUP BY p."ProviderType", upper(m."ProviderModelName" COLLATE "und-x-icu") COLLATE "C"
           HAVING count(*) > 1
       ) THEN
        RAISE EXCEPTION 'Ambiguous July aliases or provider identifiers require a catalog decision';
    END IF;

    SELECT count(*) INTO expected FROM legacy."ModelProviderMappings";
    IF expected = 0 THEN
        RETURN;
    END IF;

    INSERT INTO public."ModelAuthors" ("Id", "Name")
    VALUES (1, 'Unverified July import');
    INSERT INTO public."ModelSeries" ("Id", "AuthorId", "Name", "TokenizerType", "Parameters")
    VALUES (1, 1, 'Unverified July import', 0, '{}');

    -- Match AddDirectionalModelModalities. July had no chat flag. Treat an
    -- otherwise non-specialized model as chat and flag the result LegacyInferred.
    -- Carry the old context ceiling as a provisional input bound only.
    CREATE TEMP TABLE july_models ON COMMIT DROP AS
    WITH candidates AS (
        SELECT m.*, NOT ("SupportsImageGeneration" OR "SupportsVideoGeneration"
                         OR "SupportsEmbeddings" OR "SupportsTextToSpeech"
                         OR "SupportsAudioTranscription") AS chat
        FROM legacy."ModelProviderMappings" m
    )
    SELECT c.*,
           to_jsonb(array_remove(ARRAY[
               CASE WHEN chat OR "SupportsEmbeddings" OR "SupportsImageGeneration"
                    OR "SupportsVideoGeneration" OR "SupportsTextToSpeech" THEN 'text' END,
               CASE WHEN "SupportsVision" THEN 'image' END,
               CASE WHEN "SupportsAudioTranscription" THEN 'audio' END
           ], NULL)) AS inputs,
           to_jsonb(array_remove(ARRAY[
               CASE WHEN chat OR "SupportsAudioTranscription" THEN 'text' END,
               CASE WHEN "SupportsImageGeneration" THEN 'image' END,
               CASE WHEN "SupportsVideoGeneration" THEN 'video' END,
               CASE WHEN "SupportsTextToSpeech" THEN 'audio' END
           ], NULL)) AS outputs
    FROM candidates c;

    INSERT INTO public."Models" (
        "Id", "Name", "ModelSeriesId", "TokenizerType", "CapabilitySource", "MaxInputTokens",
        "SupportsChat", "SupportsVision", "SupportsSpeechToText", "SupportsTextToSpeech",
        "SupportsImageGeneration", "SupportsVideoGeneration", "SupportsEmbeddings",
        "SupportsFunctionCalling", "SupportsStreaming", "SupportsRerank",
        "InputModalities", "OutputModalities", "IsActive", "CreatedAt", "UpdatedAt"
    )
    SELECT "Id", "ProviderModelName", 1, 0, 1, "MaxContextTokens",
           chat, "SupportsVision", "SupportsAudioTranscription", "SupportsTextToSpeech",
           "SupportsImageGeneration", "SupportsVideoGeneration", "SupportsEmbeddings",
           "SupportsFunctionCalling", "SupportsStreaming", false,
           inputs, outputs, false, "CreatedAt", "UpdatedAt"
    FROM pg_temp.july_models;

    -- Identifiers point to provider types. Routes point to provider instances.
    INSERT INTO public."ModelIdentifiers" (
        "Id", "ModelId", "Provider", "Identifier", "IsPrimary", "IsEnabled"
    )
    SELECT m."Id", m."Id", p."ProviderType", m."ProviderModelName", false, false
    FROM pg_temp.july_models m
    JOIN public."Providers" p ON p."Id" = m."ProviderCredentialId";

    INSERT INTO public."ModelProviderMappings" (
        "Id", "ModelAlias", "ProviderModelId", "ProviderId", "ModelProviderTypeAssociationId",
        "RoutingPriority", "RoutingWeight", "IsEnabled", "CreatedAt", "UpdatedAt"
    )
    SELECT "Id", "ModelAlias", "ProviderModelName", "ProviderCredentialId", "Id",
           100, 1, false, "CreatedAt", "UpdatedAt"
    FROM pg_temp.july_models;

    IF (SELECT count(*) FROM public."ModelProviderMappings") <> expected
       OR (SELECT count(*) FROM public."ModelIdentifiers") <> expected
       OR (SELECT count(*) FROM public."Models") <> expected
       OR EXISTS (
           SELECT FROM pg_temp.july_models s
           LEFT JOIN public."ModelProviderMappings" r ON r."Id" = s."Id"
           LEFT JOIN public."Providers" p ON p."Id" = r."ProviderId"
           LEFT JOIN public."ModelIdentifiers" i ON i."Id" = r."ModelProviderTypeAssociationId"
           LEFT JOIN public."Models" m ON m."Id" = i."ModelId"
           WHERE (r."ModelAlias", r."ProviderModelId", p."Id", r."CreatedAt", r."UpdatedAt")
                 IS DISTINCT FROM (s."ModelAlias", s."ProviderModelName", s."ProviderCredentialId",
                                   s."CreatedAt", s."UpdatedAt")
              OR (i."Id", i."Provider", i."Identifier", m."Id", m."Name")
                 IS DISTINCT FROM (s."Id", p."ProviderType", s."ProviderModelName", s."Id", s."ProviderModelName")
              OR p."IsEnabled" OR r."IsEnabled" OR i."IsEnabled" OR i."IsPrimary" OR m."IsActive"
              OR i."ModelCostId" IS NOT NULL OR m."MaxOutputTokens" IS NOT NULL
              OR m."TokenizerType" <> 0 OR m."CapabilitySource" <> 1 OR m."SupportsRerank"
              OR (m."SupportsChat", m."SupportsVision", m."SupportsSpeechToText", m."SupportsTextToSpeech",
                  m."SupportsImageGeneration", m."SupportsVideoGeneration", m."SupportsEmbeddings",
                  m."SupportsFunctionCalling", m."SupportsStreaming", m."MaxInputTokens",
                  m."InputModalities", m."OutputModalities")
                 IS DISTINCT FROM
                 (s.chat, s."SupportsVision", s."SupportsAudioTranscription", s."SupportsTextToSpeech",
                  s."SupportsImageGeneration", s."SupportsVideoGeneration", s."SupportsEmbeddings",
                  s."SupportsFunctionCalling", s."SupportsStreaming", s."MaxContextTokens", s.inputs, s.outputs)
       ) THEN
        RAISE EXCEPTION 'Disabled catalog and provider mapping fields did not reconcile';
    END IF;
    RAISE NOTICE '% disabled routes require model identity, capability, tokenizer and pricing review', expected;
EXCEPTION WHEN integrity_constraint_violation OR data_exception THEN
    RAISE EXCEPTION 'Legacy catalog data is incompatible with the release schema';
END
$catalog$;
