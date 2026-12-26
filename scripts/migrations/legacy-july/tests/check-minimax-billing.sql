-- Assert the six independent fixture charges once spend processing has drained.
\set ON_ERROR_STOP on
BEGIN READ ONLY;
SET LOCAL search_path=pg_catalog, public;
DO $verify$
DECLARE
    audit_group integer;
    actual numeric;
BEGIN
    IF current_database() NOT IN ('group_app','group_repeat') THEN RAISE EXCEPTION 'Expected isolated application copy'; END IF;
    SELECT "Id" INTO STRICT audit_group FROM public."VirtualKeyGroups"
      WHERE "GroupName"='Catalog qualification';
    IF EXISTS (
        WITH charges AS (
            SELECT r."ModelName", coalesce(r."CachedInputTokens",0), r."Cost", r."BilledAtUtc" IS NOT NULL
            FROM public."RequestLogs" r JOIN public."VirtualKeys" k ON k."Id"=r."VirtualKeyId"
            WHERE k."VirtualKeyGroupId"=audit_group
        ), expected AS (VALUES
            ('MiniMax-M4',0,0.00111000,true),
            ('MiniMax-M4',400,0.00081000,true),
            ('MiniMax-M3.1-Flash',0,0.00021000,true),
            ('MiniMax-M3.1-Flash',400,0.00015600,true),
            ('image-01',0,0.00350000,true),
            ('T2V-01',0,0.43000000,true)
        )
        (SELECT * FROM charges EXCEPT ALL SELECT * FROM expected)
        UNION ALL
        (SELECT * FROM expected EXCEPT ALL SELECT * FROM charges)
    ) THEN RAISE EXCEPTION 'Charges not yet settled, duplicated, or incorrect'; END IF;
    SELECT sum(CASE WHEN "TransactionType"=1 THEN "Amount" WHEN "TransactionType"=2 THEN -"Amount" END)
      INTO actual FROM public."GroupPostings" WHERE "VirtualKeyGroupId"=audit_group;
    IF actual IS DISTINCT FROM 9.56421400 OR NOT EXISTS (
        SELECT FROM public."VirtualKeyGroups" WHERE "Id"=audit_group
          AND "Balance"=actual AND "LifetimeSpent"=0.43578600 AND "LifetimeCreditsAdded"=10
    ) OR EXISTS (
        SELECT FROM public."GroupPostings" WHERE "VirtualKeyGroupId"=audit_group
          AND "TransactionType" NOT IN (1,2)
    ) THEN RAISE EXCEPTION 'Posting and group totals did not reconcile'; END IF;
END
$verify$;
ROLLBACK;
\echo Six settled charges match the catalog and signed postings.
