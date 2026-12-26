-- Included with psql -X. Every operation fails closed on a wrong target or live traffic.
\set ON_ERROR_STOP on
\set VERBOSITY terse
BEGIN;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '2min';
SET LOCAL row_security = off;
SET LOCAL TIME ZONE 'UTC';
SET LOCAL datestyle = 'ISO, MDY';
SET LOCAL extra_float_digits = 3;
SET LOCAL bytea_output = 'hex';

SELECT current_database() = :'expected_database' AS target_matches \gset
\if :target_matches
\else
    DO $$ BEGIN RAISE EXCEPTION 'Unexpected target database'; END $$;
\endif

DO $fence$
DECLARE
    t record;
BEGIN
    -- Same transaction lock ID as ReleaseMigrationLock. Keep ingress fenced between scripts.
    IF NOT pg_try_advisory_xact_lock(7891099) THEN
        RAISE EXCEPTION 'Release migrator or another conversion is running';
    END IF;
    IF EXISTS (SELECT FROM pg_stat_activity WHERE datname = current_database()
               AND pid <> pg_backend_pid() AND backend_type = 'client backend')
        OR EXISTS (SELECT FROM pg_prepared_xacts WHERE database = current_database()) THEN
        RAISE EXCEPTION 'Drain database clients and prepared transactions before conversion';
    END IF;
    FOR t IN
        SELECT n.nspname, c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname IN ('legacy', 'public', 'conduit_july', 'wolverine_conduit_admin',
                            'wolverine_conduit_gateway', 'wolverine_queues')
          AND c.relkind = 'r' ORDER BY c.oid
    LOOP
        EXECUTE format('LOCK TABLE %I.%I IN ACCESS EXCLUSIVE MODE', t.nspname, t.relname);
    END LOOP;
END
$fence$;

-- Designed for this small, fenced July database. Never persist row data in the checkpoint.
CREATE FUNCTION pg_temp.july_manifest(schemas text[]) RETURNS jsonb LANGUAGE plpgsql AS $manifest$
DECLARE
    obj record;
    result jsonb := '{}'::jsonb;
    fingerprint jsonb;
BEGIN
    FOR obj IN
        SELECT n.nspname, c.relname, c.relkind, c.oid, c.relowner, c.relacl,
               c.relrowsecurity, c.relforcerowsecurity
        FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = ANY(schemas) AND c.relkind IN ('r','S')
    LOOP
        IF obj.relkind = 'S' THEN
            EXECUTE format('SELECT jsonb_build_array(last_value, is_called) FROM %I.%I',
                           obj.nspname, obj.relname) INTO fingerprint;
        ELSE
            EXECUTE format($sql$
                SELECT jsonb_build_array(count(*),
                    encode(sha256(coalesce(string_agg(h, ''::bytea ORDER BY h), ''::bytea)), 'hex'))
                FROM (SELECT sha256(convert_to(to_jsonb(t)::text, 'UTF8')) h FROM ONLY %I.%I t) rows
            $sql$, obj.nspname, obj.relname) INTO fingerprint;
        END IF;
        result := result || jsonb_build_object(format('%I.%I', obj.nspname, obj.relname),
            jsonb_build_array(obj.oid, obj.relowner, obj.relacl, obj.relrowsecurity,
                              obj.relforcerowsecurity, fingerprint));
    END LOOP;
    -- Also detect DDL or a disabled enforcement trigger even when no rows changed.
    SELECT to_jsonb(encode(sha256(convert_to(string_agg(def, E'\n' ORDER BY def COLLATE "C"), 'UTF8')), 'hex'))
    INTO fingerprint
    FROM (
        SELECT concat_ws('|', n.oid, n.nspname, n.nspowner, n.nspacl) def
          FROM pg_namespace n WHERE n.nspname = ANY(schemas)
        UNION ALL
        SELECT concat_ws('|', a.attrelid, a.attnum, a.attname, a.atttypid, a.atttypmod,
                         a.attnotnull, a.attidentity, a.attgenerated, d.adbin)
          FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid
          LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
          WHERE c.relnamespace::regnamespace::text = ANY(schemas) AND a.attnum > 0
        UNION ALL
        SELECT concat_ws('|', oid, conname, convalidated, pg_get_constraintdef(oid))
          FROM pg_constraint WHERE connamespace::regnamespace::text = ANY(schemas)
        UNION ALL
        SELECT indexdef FROM pg_indexes WHERE schemaname = ANY(schemas)
        UNION ALL
        SELECT concat_ws('|', t.oid, t.tgenabled, pg_get_triggerdef(t.oid))
          FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid
          WHERE c.relnamespace::regnamespace::text = ANY(schemas)
        UNION ALL
        SELECT pg_get_functiondef(oid) FROM pg_proc
          WHERE pronamespace::regnamespace::text = ANY(schemas) AND prokind IN ('f','p')
        UNION ALL
        -- Policies can change independently of the table's RLS flags.
        SELECT jsonb_build_array('policy', p.polrelid, p.polname, p.polcmd, p.polpermissive,
                                 p.polroles, pg_get_expr(p.polqual, p.polrelid),
                                 pg_get_expr(p.polwithcheck, p.polrelid))::text
          FROM pg_policy p JOIN pg_class c ON c.oid = p.polrelid
          WHERE c.relnamespace::regnamespace::text = ANY(schemas)
        UNION ALL
        SELECT s::text FROM pg_sequence s JOIN pg_class c ON c.oid = s.seqrelid
          WHERE c.relnamespace::regnamespace::text = ANY(schemas)
        UNION ALL
        -- OWNED BY is a column dependency, separate from pg_sequence and the current value.
        SELECT jsonb_build_array('owner', d.objid, d.refobjid, d.refobjsubid, d.deptype)::text
          FROM pg_depend d JOIN pg_class c ON c.oid = d.objid
          WHERE d.classid = 'pg_class'::regclass AND d.refclassid = 'pg_class'::regclass
            AND c.relkind = 'S' AND d.refobjsubid > 0 AND d.deptype IN ('a','i')
            AND c.relnamespace::regnamespace::text = ANY(schemas)
    ) definitions;
    RETURN result || jsonb_build_object('definition', fingerprint);
END
$manifest$;

CREATE FUNCTION pg_temp.july_target() RETURNS jsonb LANGUAGE sql AS $$
    SELECT pg_temp.july_manifest(ARRAY['public', 'wolverine_conduit_admin',
                                      'wolverine_conduit_gateway', 'wolverine_queues'])
$$;

CREATE FUNCTION pg_temp.july_check(checkpoint text) RETURNS void LANGUAGE plpgsql AS $$
DECLARE
    item record;
BEGIN
    SELECT * INTO STRICT item FROM conduit_july.checkpoint;
    IF item.phase <> checkpoint OR item.database_oid <> (SELECT oid FROM pg_database WHERE datname = current_database())
       OR item.archive <> pg_temp.july_manifest(ARRAY['legacy']) THEN
        RAISE EXCEPTION 'Conversion phase, database identity or legacy archive has changed';
    END IF;
    IF checkpoint = 'imported' AND item.converted IS DISTINCT FROM pg_temp.july_target() THEN
        RAISE EXCEPTION 'Converted schema, data or sequence changed. Preserve both schemas for investigation';
    END IF;
END
$$;

-- Before import, only EF history and the standalone migrator's seed records are expected.
CREATE FUNCTION pg_temp.july_check_empty() RETURNS void LANGUAGE plpgsql AS $$
DECLARE
    t record;
    n bigint;
BEGIN
    FOR t IN SELECT schemaname, tablename FROM pg_tables
             WHERE schemaname IN ('public','wolverine_conduit_admin','wolverine_conduit_gateway','wolverine_queues')
    LOOP
        EXECUTE format('SELECT count(*) FROM %I.%I', t.schemaname, t.tablename) INTO n;
        IF n <> 0 AND NOT (t.schemaname = 'public' AND (
            (t.tablename = '__EFMigrationsHistory' AND n <= 62)
            OR (t.tablename = 'GlobalSettings' AND n <= 3)
            OR (t.tablename = 'MediaRetentionPolicies' AND n <= 1))) THEN
            RAISE EXCEPTION 'Found unexpected writes before import';
        END IF;
    END LOOP;
END
$$;
