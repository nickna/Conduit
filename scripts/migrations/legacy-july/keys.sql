-- Run inside the conversion transaction. July budgets are spending ceilings.
-- They cannot establish a prepaid balance or the identity of a wallet owner.
DO $keys$
BEGIN
    IF to_regclass('pg_temp.july_import_guard') IS NULL THEN
        RAISE EXCEPTION 'Only run this module through import.sql';
    END IF;
    IF EXISTS (
        SELECT FROM legacy."VirtualKeys"
        WHERE "CurrentSpend" IS DISTINCT FROM 0 OR "MaxBudget" IS NOT NULL
    ) OR EXISTS (SELECT FROM legacy."VirtualKeySpendHistory")
      OR EXISTS (SELECT FROM legacy."RequestLogs") THEN
        RAISE EXCEPTION 'Legacy usage or budget requires a reviewed financial conversion';
    END IF;

    -- Both Gateways look up a lower-case hexadecimal SHA-256 digest.
    IF EXISTS (
        SELECT FROM legacy."VirtualKeys"
        WHERE "Id" <= 0 OR "KeyHash" COLLATE "C" !~ '^[0-9a-f]{64}$'
    ) THEN
        RAISE EXCEPTION 'Unsupported legacy virtual key identity or hash format';
    END IF;

    IF EXISTS (SELECT FROM public."VirtualKeys")
        OR EXISTS (SELECT FROM public."VirtualKeyGroups") THEN
        RAISE EXCEPTION 'Virtual key import requires empty destination tables';
    END IF;

    -- One isolated group per key. No external identity, wallet, or opening entry.
    -- The current schema has no group enable flag. Gate access on each key.
    INSERT INTO public."VirtualKeyGroups" (
        "Id", "GroupName", "ExternalGroupId", "Balance", "LifetimeCreditsAdded",
        "LifetimeSpent", "CreatedAt", "UpdatedAt"
    )
    SELECT "Id", 'Quarantined legacy key ' || "Id", NULL, 0, 0, 0, now(), now()
    FROM legacy."VirtualKeys";

    -- The original enable state and inactive budget dates stay in legacy.
    INSERT INTO public."VirtualKeys" (
        "Id", "VirtualKeyGroupId", "IsEnabled", "KeyName", "KeyHash", "Description",
        "ExpiresAt", "CreatedAt", "UpdatedAt", "Metadata", "AllowedModels",
        "RateLimitRpm", "RateLimitRpd", "RowVersion"
    )
    SELECT "Id", "Id", false, "KeyName", "KeyHash", "Description",
           "ExpiresAt", "CreatedAt", "UpdatedAt", "Metadata", "AllowedModels",
           "RateLimitRpm", "RateLimitRpd", "RowVersion"
    FROM legacy."VirtualKeys";

    IF EXISTS (
        SELECT FROM legacy."VirtualKeys" s
        FULL JOIN public."VirtualKeys" k ON k."Id" = s."Id"
        FULL JOIN public."VirtualKeyGroups" g ON g."Id" = k."VirtualKeyGroupId"
        WHERE s."Id" IS NULL OR k."Id" IS NULL OR g."Id" IS DISTINCT FROM s."Id"
           OR k."IsEnabled" IS DISTINCT FROM false OR g."ExternalGroupId" IS NOT NULL
           OR g."Balance" <> 0 OR g."LifetimeCreditsAdded" <> 0 OR g."LifetimeSpent" <> 0
           OR k."AllowedFunctionConfigurationIds" IS NOT NULL
           OR (k."KeyName", k."KeyHash", k."Description", k."ExpiresAt", k."CreatedAt",
               k."UpdatedAt", k."Metadata", k."AllowedModels", k."RateLimitRpm",
               k."RateLimitRpd", k."RowVersion")
              IS DISTINCT FROM
              (s."KeyName", s."KeyHash", s."Description", s."ExpiresAt", s."CreatedAt",
               s."UpdatedAt", s."Metadata", s."AllowedModels", s."RateLimitRpm",
               s."RateLimitRpd", s."RowVersion")
    ) THEN
        RAISE EXCEPTION 'Legacy key preservation or group isolation check failed';
    END IF;

    IF EXISTS (SELECT FROM public."VirtualKeyGroupTransactions")
        OR EXISTS (SELECT FROM public."GroupPostings")
        OR EXISTS (SELECT FROM public."FundingBindings")
        OR EXISTS (SELECT FROM public."FundingReceipts")
        OR EXISTS (SELECT FROM public."VirtualKeySpendHistory") THEN
        RAISE EXCEPTION 'Quarantined virtual keys must have no financial activity';
    END IF;
END;
$keys$;
