SELECT pg_temp.july_check('imported');

DO $verify$
DECLARE
    identity_column record;
    highest bigint;
    proposed bigint;
BEGIN
    IF EXISTS (SELECT FROM pg_constraint WHERE connamespace IN ('public'::regnamespace, 'legacy'::regnamespace)
                   AND NOT convalidated)
       OR EXISTS (SELECT FROM pg_constraint fk JOIN pg_class f ON fk.confrelid = f.oid
                  WHERE fk.contype = 'f' AND (fk.connamespace = 'legacy'::regnamespace)
                        <> (f.relnamespace = 'legacy'::regnamespace))
       OR EXISTS (SELECT FROM pg_index i JOIN pg_class c ON i.indrelid = c.oid
                  WHERE c.relnamespace IN ('public'::regnamespace,'legacy'::regnamespace)
                    AND (NOT i.indisvalid OR NOT i.indisready))
       OR (SELECT count(*) FROM pg_trigger t JOIN pg_class c ON t.tgrelid = c.oid
           WHERE c.relnamespace = 'public'::regnamespace AND NOT t.tgisinternal AND t.tgenabled = 'O') <> 12 THEN
        RAISE EXCEPTION 'Unexpected constraint, index or trigger state';
    END IF;
    IF EXISTS (SELECT FROM public."Providers" WHERE "IsEnabled")
       OR EXISTS (SELECT FROM public."ProviderKeyCredentials" WHERE "IsEnabled" OR "IsPrimary")
       OR EXISTS (SELECT FROM public."ModelProviderMappings" WHERE "IsEnabled")
       OR EXISTS (SELECT FROM public."ModelIdentifiers" WHERE "IsEnabled")
       OR EXISTS (SELECT FROM public."Models" WHERE "IsActive")
       OR EXISTS (SELECT FROM public."VirtualKeys" WHERE "IsEnabled")
       OR EXISTS (SELECT FROM public."VirtualKeyGroups" WHERE "ExternalGroupId" IS NOT NULL
                   OR "Balance" <> 0 OR "LifetimeSpent" <> 0 OR "LifetimeCreditsAdded" <> 0)
       OR EXISTS (SELECT FROM public."FundingBindings")
       OR EXISTS (SELECT FROM public."FundingReceipts")
       OR EXISTS (SELECT FROM public."VirtualKeyGroupTransactions")
       OR EXISTS (SELECT FROM public."GroupPostings")
       OR EXISTS (SELECT FROM public."ModelCosts") THEN
        RAISE EXCEPTION 'A converted record is active or financial state is present';
    END IF;
    FOR identity_column IN SELECT table_name, column_name FROM information_schema.columns
                           WHERE table_schema = 'public' AND is_identity = 'YES'
    LOOP
        EXECUTE format('SELECT max(%I) FROM public.%I', identity_column.column_name, identity_column.table_name)
            INTO highest;
        EXECUTE format('SELECT last_value + is_called::int FROM %s',
            pg_get_serial_sequence(format('public.%I', identity_column.table_name), identity_column.column_name)::regclass)
            INTO proposed;
        IF proposed <= highest THEN
            RAISE EXCEPTION 'Next identity would collide on %', identity_column.table_name;
        END IF;
    END LOOP;
END
$verify$;

SELECT (SELECT count(*) FROM public."Providers") AS disabled_providers,
       (SELECT count(*) FROM legacy."ProviderCredentials") -
       (SELECT count(*) FROM public."ProviderKeyCredentials") AS archived_only_credentials,
       (SELECT count(*) FROM public."ModelProviderMappings") AS disabled_routes,
       (SELECT count(*) FROM public."VirtualKeys") AS disabled_keys,
       (SELECT count(*) FROM legacy."ProviderHealthRecords") AS archived_health_records,
       (SELECT count(*) FROM public."FundingBindings") AS bindings;
