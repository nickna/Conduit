\set ON_ERROR_STOP 1
-- psql -X -qAt -v expected=N. N counts every completed request, including
-- preflight and discarded warm-ups. Omit N for counters with passed=null.
\if :{?expected}
\else
    \set expected ''
\endif
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL statement_timeout = '30s';
SELECT g."Id" AS group_id, k."Id" AS key_id
FROM "VirtualKeyGroups" g JOIN "VirtualKeys" k ON k."VirtualKeyGroupId" = g."Id"
WHERE g."ExternalGroupId" = 'bench-1965'
\gset

WITH plan AS (
    SELECT nullif(:'expected', '')::bigint AS expected, 0.00007500::numeric AS price
), logs AS (
    SELECT count(*) AS requests, coalesce(sum("Cost"), 0) AS logged_cost,
        count(*) FILTER (WHERE "ModelName" = 'native-aot-model'
            AND "InputTokens" = 10 AND "OutputTokens" = 5 AND "Cost" = price
            AND "BilledAtUtc" IS NOT NULL AND "StatusCode" = 200
            AND "ProviderId" = 196501 AND "ModelProviderMappingId" = 196507
            AND "RequestPath" = '/v1/chat/completions') AS good_logs
    FROM "RequestLogs" CROSS JOIN plan WHERE "VirtualKeyId" = :key_id
), audit AS (
    SELECT count(*) AS audits, count(DISTINCT "RequestId") AS distinct_audit_ids,
        coalesce(sum("CalculatedCost"), 0) AS audited_cost,
        count(*) FILTER (WHERE "EventType" = 1 AND "Model" = 'native-aot-model'
            AND "VirtualKeyId" = :key_id AND "CalculatedCost" = price
            AND "RequestPath" = '/v1/chat/completions' AND "HttpStatusCode" = 200
            AND "FailureReason" IS NULL AND NOT "IsEstimated") AS good_audits
    FROM "BillingAuditEvents" CROSS JOIN plan
    WHERE "VirtualKeyId" = :key_id OR "VirtualKeyGroupId" = :group_id
), history AS (
    -- Batch spend posts directly to the group ledger. This legacy per-key table
    -- is diagnostic only. It is not a second source of charges.
    SELECT count(*) AS history_rows, coalesce(sum("Amount"), 0) AS history_amount
    FROM "VirtualKeySpendHistory" WHERE "VirtualKeyId" = :key_id
), tx AS (
    SELECT * FROM "VirtualKeyGroupTransactions" WHERE "VirtualKeyGroupId" = :group_id
), debits AS (
    -- A committed batch can settle many requests. Test its value and identity.
    SELECT count(*) AS ledger_rows,
        count(*) FILTER (WHERE "TransactionType" = 2 AND NOT "IsDeleted"
            AND "Amount" > 0 AND mod("Amount", price) = 0
            AND nullif("IdempotencyKey", '') IS NOT NULL) AS valid_debits,
        count(DISTINCT "IdempotencyKey") AS distinct_ledger_ids,
        coalesce(sum("Amount") FILTER (WHERE "TransactionType" = 2 AND NOT "IsDeleted"), 0) AS debit_amount
    FROM tx CROSS JOIN plan
), ordered AS (
    SELECT p.*, row_number() OVER (ORDER BY "Sequence") AS ordinal,
        100 - sum("Amount") OVER (ORDER BY "Sequence") AS expected_balance
    FROM "GroupPostings" p WHERE "VirtualKeyGroupId" = :group_id
), postings AS (
    SELECT count(*) AS posting_rows,
        count(*) FILTER (WHERE p."Sequence" = p.ordinal
            AND p."BalanceAfter" = p.expected_balance
            AND p."TransactionType" = t."TransactionType"
            AND p."Amount" = t."Amount" AND p."BalanceAfter" = t."BalanceAfter"
            AND p."IdempotencyKey" = t."IdempotencyKey") AS valid_postings
    FROM ordered p LEFT JOIN tx t ON t."Id" = p."TransactionId"
), totals AS (
    SELECT :group_id AS group_id, :key_id AS key_id, expected, expected * price AS expected_cost,
        g."Balance" AS balance, g."LifetimeSpent" AS spent, g."LifetimeCreditsAdded" AS credits,
        logs.*, audit.*, history.*, debits.*, postings.*
    FROM "VirtualKeyGroups" g CROSS JOIN plan CROSS JOIN logs CROSS JOIN audit
        CROSS JOIN history CROSS JOIN debits CROSS JOIN postings
    WHERE g."Id" = :group_id
)
SELECT row_to_json(snapshot) FROM (
    SELECT totals.*, CASE WHEN expected IS NOT NULL THEN
        expected >= 0 AND requests = expected AND good_logs = expected AND logged_cost = expected_cost
        AND audits = expected AND distinct_audit_ids = expected AND good_audits = expected
        AND audited_cost = expected_cost AND debit_amount = expected_cost
        AND ledger_rows = valid_debits AND distinct_ledger_ids = ledger_rows
        AND posting_rows = ledger_rows AND valid_postings = ledger_rows
        AND credits = 100 AND spent = expected_cost AND balance = 100 - expected_cost
        END AS passed
    FROM totals
) snapshot;
COMMIT;
