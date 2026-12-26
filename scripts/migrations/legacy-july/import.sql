\set ON_ERROR_STOP on
\ir common.sql
SELECT pg_temp.july_check('staged');
SELECT pg_temp.july_check_empty();

DO $release$
BEGIN
    -- Sorted scripts/ci/managed-qualification/schema.json previous + upgrade, LF-joined.
    IF (SELECT encode(sha256(convert_to(string_agg("MigrationId", E'\n'
                  ORDER BY "MigrationId" COLLATE "C"), 'UTF8')), 'hex')
        FROM public."__EFMigrationsHistory") IS DISTINCT FROM
        '06b2ff83a303902f5c294af38a81b077fdf09e9740f91ffeb6b3879cae3f6ebf'
        OR (SELECT count(*) FROM pg_tables WHERE schemaname = 'public') <> 51
        OR (SELECT count(*) FROM pg_tables WHERE schemaname = 'wolverine_conduit_admin') <> 11
        OR (SELECT count(*) FROM pg_tables WHERE schemaname = 'wolverine_conduit_gateway') <> 11
        OR (SELECT count(*) FROM pg_tables WHERE schemaname = 'wolverine_queues') <> 12
        OR (SELECT count(*) FROM public."GlobalSettings") <> 3
        OR (SELECT count(*) FROM public."MediaRetentionPolicies") <> 1 THEN
        RAISE EXCEPTION 'Run the qualified standalone migrator including Wolverine and seed data first';
    END IF;
    -- Pin the three settings and default retention policy independently of creation timestamps.
    IF (SELECT encode(sha256(convert_to(string_agg(row_data::text, E'\n'
              ORDER BY row_data::text COLLATE "C"), 'UTF8')), 'hex')
        FROM (SELECT to_jsonb(s) - 'CreatedAt' - 'UpdatedAt' AS row_data FROM public."GlobalSettings" s
              UNION ALL
              SELECT to_jsonb(s) - 'CreatedAt' - 'UpdatedAt' FROM public."MediaRetentionPolicies" s) seeds)
        IS DISTINCT FROM '5a8346d327c79bc24afc8c91ce7abb45f805f0cb604303851a08185a874b68e9' THEN
        RAISE EXCEPTION 'Standalone migrator seed values have changed';
    END IF;
END
$release$;

-- Funding triggers resolve their table references in the application's public schema.
SET LOCAL search_path = pg_catalog, public, pg_temp;
CREATE TEMP TABLE july_import_guard (id int) ON COMMIT DROP;
\ir providers.sql
\ir catalog.sql
\ir keys.sql

SET CONSTRAINTS ALL IMMEDIATE;
SET LOCAL search_path = pg_catalog, pg_temp;
-- ALTER SEQUENCE RESTART participates in rollback. setval would survive a failed conversion.
DO $restart$
DECLARE
    name text;
    next_id bigint;
    seq regclass;
BEGIN
    FOREACH name IN ARRAY ARRAY['Providers','ProviderKeyCredentials','GlobalSettings','ModelAuthors',
        'ModelSeries','Models','ModelIdentifiers','ModelProviderMappings','VirtualKeys','VirtualKeyGroups']
    LOOP
        seq := pg_get_serial_sequence(format('public.%I', name), 'Id')::regclass;
        EXECUTE format('SELECT max("Id")::bigint + 1 FROM public.%I', name) INTO next_id;
        IF next_id IS NOT NULL THEN
            EXECUTE format('ALTER SEQUENCE %s RESTART WITH %s', seq, next_id);
        END IF;
    END LOOP;
END
$restart$;

SELECT pg_temp.july_check('staged');
UPDATE conduit_july.checkpoint SET phase = 'imported', converted = pg_temp.july_target();
\ir checks.sql
COMMIT;
\echo Conversion committed with disabled credentials, keys and routes. Keep traffic fenced.
