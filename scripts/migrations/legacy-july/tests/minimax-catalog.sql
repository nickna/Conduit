-- Offline qualification on a disposable application copy only.
-- Source https://platform.minimax.io/docs/pricing/overview
-- USD standard international pay-as-you-go fixture, 2026-12-26. No markup or customer pricing policy.
-- Never run on the preserved migration/rollback database. The independent copy must be sanitized.
\set ON_ERROR_STOP on
\set VERBOSITY terse
BEGIN;
SET LOCAL lock_timeout = '3s';
SET LOCAL search_path = pg_catalog, public, pg_temp;
DO $catalog$
DECLARE
    provider_id integer;
    author_id integer;
    series_id integer;
    model_id integer;
    identifier_id integer;
    cost_id integer;
    r record;
BEGIN
    IF current_database() NOT IN ('group_app','group_app_check') OR NOT EXISTS (
         SELECT FROM conduit_july.checkpoint WHERE phase='imported'
          AND database_oid <> (SELECT oid FROM pg_database WHERE datname=current_database()))
       OR EXISTS (SELECT FROM public."ModelCosts")
       OR EXISTS (SELECT FROM public."Providers" WHERE "IsEnabled" OR "BaseUrl" IS DISTINCT FROM 'http://127.0.0.1:57374')
       OR EXISTS (SELECT FROM public."ProviderKeyCredentials" WHERE "IsEnabled" OR "ApiKey" IS NULL
                 OR "ApiKey" NOT LIKE 'fixture-%' OR "BaseUrl" IS NOT NULL OR "SecretSettings" IS NOT NULL)
       OR EXISTS (SELECT FROM public."ModelProviderMappings" WHERE "IsEnabled")
       OR NOT EXISTS (SELECT FROM public."ModelProviderMappings" WHERE "ModelAlias"='image-01') THEN
        RAISE EXCEPTION 'Expected an isolated, sanitized, unpriced July application clone';
    END IF;
    -- ProviderType.MiniMax = 6. TokenizerType.MiniMax = 19 (approximate).
    SELECT "Id" INTO STRICT provider_id FROM public."Providers"
     WHERE "ProviderType"=6 AND NOT "TrustProviderReportedCosts" AND "ProviderCostMarkupMultiplier"=1;
    INSERT INTO public."ModelAuthors" ("Name") VALUES ('MiniMax') RETURNING "Id" INTO author_id;
    -- PricingModel values are Standard (0), PerImage (5) and PerVideo (1).
    FOR r IN SELECT * FROM (VALUES
        ('MiniMax-M4','chat',19,0,0.80,3.10,0.05,NULL::text),
        ('MiniMax-M3.1-Flash','chat',19,0,0.15,0.60,0.015,NULL),
        ('image-01','image',0,5,0,0,NULL,'{"baseRate":0.0035}'),
        ('T2V-01','video',0,1,0,0,NULL,'{"rates":{"720p_6":0.43}}')
    ) AS rates(model,kind,tokenizer,pricing,input_rate,output_rate,cache_rate,config)
    LOOP
        INSERT INTO public."ModelSeries" ("AuthorId","Name","TokenizerType","Parameters")
            VALUES (author_id,r.model,r.tokenizer,'{}') RETURNING "Id" INTO series_id;
        IF r.model='image-01' THEN
            SELECT i."Id",i."ModelId" INTO STRICT identifier_id,model_id
            FROM public."ModelProviderMappings" m JOIN public."ModelIdentifiers" i
              ON m."ModelProviderTypeAssociationId"=i."Id"
            WHERE m."ProviderId"=provider_id AND m."ModelAlias"=r.model AND m."ProviderModelId"=r.model
              AND i."Identifier"=r.model AND i."Provider"=6 AND i."ModelCostId" IS NULL;
            UPDATE public."Models" SET "ModelSeriesId"=series_id,"IsActive"=true,"CapabilitySource"=4,
              "CapabilitiesLastVerifiedAt"=now(),"UpdatedAt"=now() WHERE "Id"=model_id AND "SupportsImageGeneration";
            IF NOT FOUND THEN RAISE EXCEPTION 'Unexpected image capabilities'; END IF;
            UPDATE public."ModelProviderMappings" SET "IsEnabled"=true,"UpdatedAt"=now()
              WHERE "ModelProviderTypeAssociationId"=identifier_id AND "ProviderId"=provider_id;
        ELSE
            -- Conservative test profile. Never change the meaning of a legacy alias.
            INSERT INTO public."Models" ("Name","ModelSeriesId","TokenizerType","CapabilitySource","MaxInputTokens",
                "SupportsChat","SupportsVision","SupportsSpeechToText","SupportsTextToSpeech",
                "SupportsImageGeneration","SupportsVideoGeneration","SupportsEmbeddings","SupportsFunctionCalling",
                "SupportsStreaming","SupportsRerank","InputModalities","OutputModalities","IsActive",
                "CapabilitiesLastVerifiedAt","CreatedAt","UpdatedAt")
             VALUES (r.model,series_id,r.tokenizer,4,CASE WHEN r.kind='chat' THEN 1000000 END,
                r.kind='chat',false,false,false,false,r.kind='video',false,false,false,false,
                '["text"]'::jsonb,CASE WHEN r.kind='chat' THEN '["text"]'::jsonb ELSE '["video"]'::jsonb END,
                true,now(),now(),now()) RETURNING "Id" INTO model_id;
            INSERT INTO public."ModelIdentifiers" ("ModelId","Provider","Identifier","IsPrimary","IsEnabled")
              VALUES (model_id,6,r.model,true,true) RETURNING "Id" INTO identifier_id;
            INSERT INTO public."ModelProviderMappings" ("ModelAlias","ProviderModelId","ProviderId",
                "ModelProviderTypeAssociationId","RoutingPriority","RoutingWeight","IsEnabled","CreatedAt","UpdatedAt")
              VALUES (r.model,r.model,provider_id,identifier_id,100,1,true,now(),now());
        END IF;
        INSERT INTO public."ModelCosts" ("CostName","PricingModel","PricingConfiguration","ModelType",
            "InputCostPerMillionTokens","OutputCostPerMillionTokens","CachedInputCostPerMillionTokens",
            "CreatedAt","UpdatedAt","IsActive","EffectiveDate","Priority","SupportsBatchProcessing","Description")
          VALUES ('MiniMax fixture '||r.model, r.pricing, r.config, r.kind,r.input_rate,r.output_rate,r.cache_rate,
            now(),now(),true,now(),1,false,'Isolated list-rate rehearsal only') RETURNING "Id" INTO cost_id;
        UPDATE public."ModelIdentifiers" SET "IsEnabled"=true,"IsPrimary"=true,"ModelCostId"=cost_id
        WHERE "Id"=identifier_id AND "ModelCostId" IS NULL;
        IF NOT FOUND THEN RAISE EXCEPTION 'Existing price or missing model identifier'; END IF;
    END LOOP;
    UPDATE public."Providers" SET "IsEnabled"=true,"UpdatedAt"=now() WHERE "Id"=provider_id;
    UPDATE public."ProviderKeyCredentials" SET "IsEnabled"=true,"IsPrimary"=true,"UpdatedAt"=now()
     WHERE "ProviderId"=provider_id;
    IF NOT FOUND OR (SELECT count(*) FROM public."ProviderKeyCredentials" WHERE "IsEnabled")<>1
       OR (SELECT count(*) FROM public."ModelProviderMappings" WHERE "IsEnabled")<>4 THEN
        RAISE EXCEPTION 'Unexpected enabled provider or routes';
    END IF;
END
$catalog$;
COMMIT;
