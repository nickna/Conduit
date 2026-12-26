\set ON_ERROR_STOP on
\ir common.sql
-- Pre-activation only. Retain the entire replacement, including partially created schemas.
SELECT :'before_activation' = 'yes' AS fenced \gset
\if :fenced
\else
    DO $$ BEGIN RAISE EXCEPTION 'Rollback requires confirmation of the pre-activation fence'; END $$;
\endif
DO $rollback$
DECLARE
    state text;
    ns text;
BEGIN
    SELECT phase INTO STRICT state FROM conduit_july.checkpoint;
    IF state NOT IN ('staged','imported') THEN
        RAISE EXCEPTION 'No reversible conversion at this checkpoint';
    END IF;
    PERFORM pg_temp.july_check(state);
    IF state = 'staged' THEN
        PERFORM pg_temp.july_check_empty();
    END IF;
    FOREACH ns IN ARRAY ARRAY['public','wolverine_conduit_admin','wolverine_conduit_gateway','wolverine_queues']
    LOOP
        IF to_regnamespace(ns) IS NOT NULL THEN
            EXECUTE format('REVOKE ALL ON SCHEMA %I FROM PUBLIC', ns);
            EXECUTE format('ALTER SCHEMA %I RENAME TO %I', ns, 'retired_' || ns);
        END IF;
    END LOOP;
END
$rollback$;
ALTER SCHEMA legacy RENAME TO public;
GRANT USAGE ON SCHEMA public TO PUBLIC;
UPDATE conduit_july.checkpoint SET phase = 'reverted';
COMMIT;
\echo Original public schema restored. Retired schemas retained for inspection.
