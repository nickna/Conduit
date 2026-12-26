\set ON_ERROR_STOP on
\ir common.sql

DO $preflight$
DECLARE
    t record;
    populated boolean;
BEGIN
    IF EXISTS (SELECT FROM pg_namespace WHERE nspname !~ '^pg_'
               AND nspname NOT IN ('information_schema','public'))
       OR EXISTS (SELECT FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relkind NOT IN ('r','i','S'))
       OR EXISTS (SELECT FROM pg_proc WHERE pronamespace = 'public'::regnamespace)
       OR EXISTS (SELECT FROM pg_largeobject_metadata)
       OR EXISTS (SELECT FROM pg_event_trigger) THEN
        RAISE EXCEPTION 'Expected a fresh July copy without additional schemas, functions or storage';
    END IF;
    IF NOT EXISTS (SELECT FROM pg_namespace WHERE nspname = 'public'
                    AND nspowner = 'pg_database_owner'::regrole
                    AND nspacl = '{pg_database_owner=UC/pg_database_owner,=U/pg_database_owner}'::aclitem[]) THEN
        RAISE EXCEPTION 'Unexpected schema grants or owner. Review role isolation on a new copy';
    END IF;

    IF (SELECT array_agg(tablename::text ORDER BY tablename COLLATE "C")
        FROM pg_tables WHERE schemaname = 'public') IS DISTINCT FROM ARRAY[
        'AsyncTasks','AudioCosts','AudioProviderConfigs','AudioUsageLogs','BatchOperationHistory',
        'CacheConfigurationAudits','CacheConfigurations','FallbackConfigurations','FallbackModelMappings',
        'GlobalSettings','IpFilters','MediaLifecycleRecords','MediaRecords','ModelCosts','ModelDeployments',
        'ModelProviderMappings','Notifications','ProviderCredentials','ProviderHealthConfigurations',
        'ProviderHealthRecords','RequestLogs','RouterConfigEntity','VirtualKeySpendHistory','VirtualKeys',
        '__EFMigrationsHistory'] OR
        (SELECT array_agg("MigrationId"::text) FROM public."__EFMigrationsHistory")
             IS DISTINCT FROM ARRAY['20250723043111_InitialCreate'] THEN
        RAISE EXCEPTION 'This conversion supports only the July 23, 2025 InitialCreate inventory';
    END IF;
    FOR t IN SELECT tablename FROM pg_tables WHERE schemaname = 'public'
             AND tablename NOT IN ('__EFMigrationsHistory','GlobalSettings','ModelProviderMappings',
                 'ProviderCredentials','ProviderHealthConfigurations','ProviderHealthRecords','VirtualKeys')
    LOOP
        EXECUTE format('SELECT EXISTS (SELECT FROM public.%I)', t.tablename) INTO populated;
        IF populated THEN
            RAISE EXCEPTION 'Unsupported populated table % requires a separate conversion', t.tablename;
        END IF;
    END LOOP;
    IF EXISTS (SELECT FROM public."VirtualKeys" WHERE "CurrentSpend" IS DISTINCT FROM 0 OR "MaxBudget" IS NOT NULL) THEN
        RAISE EXCEPTION 'Usage or budget requires a reviewed opening';
    END IF;
END
$preflight$;

ALTER SCHEMA public RENAME TO legacy;
REVOKE ALL ON SCHEMA legacy FROM PUBLIC;
CREATE SCHEMA public AUTHORIZATION pg_database_owner;
GRANT USAGE ON SCHEMA public TO PUBLIC;
CREATE SCHEMA conduit_july;
REVOKE ALL ON SCHEMA conduit_july FROM PUBLIC;
CREATE TABLE conduit_july.checkpoint (
    singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
    database_oid oid NOT NULL,
    phase text NOT NULL CHECK (phase IN ('staged','imported','reverted')),
    archive jsonb NOT NULL,
    converted jsonb
);
INSERT INTO conduit_july.checkpoint (database_oid, phase, archive)
SELECT oid, 'staged', pg_temp.july_manifest(ARRAY['legacy']) FROM pg_database WHERE datname = current_database();
COMMIT;
\echo July schema isolated. Keep clients stopped and run the release migrator.
