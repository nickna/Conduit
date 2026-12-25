// SQL-only metadata for a ledger shared by the managed EF and typed Npgsql writers.
// No service-specific writer can skip sequence allocation.
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConduitLLM.Configuration.Migrations;

/// <inheritdoc />
public partial class _20261224000000_AddFundingAndPostingExport : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Historical transaction IDs describe allocation order, not commit order. Leave
        // them untouched. Every binding starts at a locked, verified opening checkpoint.
        migrationBuilder.Sql("""
            CREATE TABLE "GroupPostings" (
                "VirtualKeyGroupId" integer NOT NULL REFERENCES "VirtualKeyGroups" ("Id") ON DELETE CASCADE,
                "Sequence" bigint NOT NULL CHECK ("Sequence" > 0),
                "TransactionId" bigint NOT NULL UNIQUE,
                "TransactionType" integer NOT NULL,
                "Amount" numeric(20,8) NOT NULL,
                "BalanceAfter" numeric(20,8) NOT NULL,
                "ReferenceType" integer NOT NULL,
                "ReferenceId" text,
                "IdempotencyKey" text,
                "BillingWindowStartUtc" timestamptz,
                "CreatedAt" timestamptz NOT NULL,
                "InitiatedBy" text NOT NULL,
                "Description" text,
                PRIMARY KEY ("VirtualKeyGroupId", "Sequence")
            );

            CREATE TABLE "FundingBindings" (
                "VirtualKeyGroupId" integer PRIMARY KEY REFERENCES "VirtualKeyGroups" ("Id") ON DELETE RESTRICT,
                "BindingId" text NOT NULL UNIQUE CHECK (
                    length("BindingId") BETWEEN 1 AND 256
                    AND "BindingId" !~ '^[[:space:]]|[[:space:]]$|[[:cntrl:]]'),
                "BindingVersion" bigint NOT NULL CHECK ("BindingVersion" > 0),
                "WalletId" text NOT NULL CHECK (length(btrim("WalletId")) BETWEEN 1 AND 256),
                "ExternalGroupId" text NOT NULL UNIQUE CHECK (
                    length("ExternalGroupId") BETWEEN 1 AND 100
                    AND "ExternalGroupId" !~ '^[[:space:]]|[[:space:]]$|[[:cntrl:]]'),
                "Environment" text NOT NULL CHECK (length(btrim("Environment")) BETWEEN 1 AND 100),
                "ServiceId" text NOT NULL CHECK (length(btrim("ServiceId")) BETWEEN 1 AND 50),
                "WalletSequence" bigint NOT NULL DEFAULT 0 CHECK ("WalletSequence" >= 0),
                "OpeningBalance" numeric(19,8) NOT NULL,
                "OpeningSequence" bigint NOT NULL CHECK ("OpeningSequence" >= 0),
                "HealthSequence" bigint NOT NULL DEFAULT 0 CHECK ("HealthSequence" >= 0),
                "AdmissionUntil" timestamptz,
                "CreatedAt" timestamptz NOT NULL DEFAULT now(),
                UNIQUE ("Environment", "WalletId"),
                UNIQUE ("VirtualKeyGroupId", "BindingId", "BindingVersion")
            );

            CREATE TABLE "FundingReceipts" (
                "OperationId" text PRIMARY KEY CHECK (length(btrim("OperationId")) BETWEEN 1 AND 92),
                "VirtualKeyGroupId" integer NOT NULL,
                "BindingId" text NOT NULL,
                "BindingVersion" bigint NOT NULL,
                "WalletSequence" bigint NOT NULL CHECK ("WalletSequence" > 0),
                "Amount" numeric(19,8) NOT NULL CHECK ("Amount" <> 0),
                "Reason" text NOT NULL,
                "SourceReference" text NOT NULL,
                "CorrelationId" text NOT NULL,
                "TransactionId" bigint NOT NULL UNIQUE REFERENCES "VirtualKeyGroupTransactions" ("Id") ON DELETE RESTRICT,
                UNIQUE ("VirtualKeyGroupId", "WalletSequence"),
                FOREIGN KEY ("VirtualKeyGroupId", "BindingId", "BindingVersion")
                    REFERENCES "FundingBindings" ("VirtualKeyGroupId", "BindingId", "BindingVersion")
            );

            CREATE FUNCTION conduit_preserve_export() RETURNS trigger LANGUAGE plpgsql AS $preserve$
            BEGIN
                -- Preserve existing cascade behavior for unbound groups only.
                IF TG_OP = 'DELETE' AND TG_TABLE_NAME = 'GroupPostings' AND NOT EXISTS (
                    SELECT 1 FROM "VirtualKeyGroups" WHERE "Id" = OLD."VirtualKeyGroupId") THEN
                    RETURN OLD;
                END IF;
                RAISE EXCEPTION 'Exported financial records are immutable' USING ERRCODE = '23514';
            END;
            $preserve$;
            CREATE TRIGGER preserve_group_postings BEFORE UPDATE OR DELETE ON "GroupPostings"
                FOR EACH ROW EXECUTE FUNCTION conduit_preserve_export();
            CREATE TRIGGER preserve_funding_receipts BEFORE UPDATE OR DELETE ON "FundingReceipts"
                FOR EACH ROW EXECUTE FUNCTION conduit_preserve_export();
            CREATE TRIGGER preserve_funding_bindings BEFORE DELETE ON "FundingBindings"
                FOR EACH ROW EXECUTE FUNCTION conduit_preserve_export();

            CREATE FUNCTION conduit_bind_wallet() RETURNS trigger LANGUAGE plpgsql AS $bind$
            BEGIN
                IF TG_OP = 'INSERT' THEN
                    SELECT "Balance" INTO NEW."OpeningBalance" FROM "VirtualKeyGroups"
                        WHERE "Id" = NEW."VirtualKeyGroupId" AND "ExternalGroupId" = NEW."ExternalGroupId"
                        FOR NO KEY UPDATE;
                    IF NOT FOUND THEN
                        RAISE EXCEPTION 'Funding binding owner mismatch' USING ERRCODE = '23514';
                    END IF;
                    -- Serialize assignment of an external owner with concurrent group creation.
                    PERFORM pg_advisory_xact_lock(hashtextextended(NEW."ExternalGroupId", 4157));
                    IF EXISTS (SELECT 1 FROM "VirtualKeyGroups"
                            WHERE "ExternalGroupId" = NEW."ExternalGroupId" AND "Id" <> NEW."VirtualKeyGroupId") THEN
                        RAISE EXCEPTION 'Ambiguous funding binding owner' USING ERRCODE = '23514';
                    END IF;
                    SELECT COALESCE(max("Sequence"), 0) INTO NEW."OpeningSequence" FROM "GroupPostings"
                        WHERE "VirtualKeyGroupId" = NEW."VirtualKeyGroupId";
                    IF NEW."WalletSequence" <> 0 OR NEW."HealthSequence" <> 0 OR NEW."AdmissionUntil" IS NOT NULL THEN
                        RAISE EXCEPTION 'A binding must start paused at wallet sequence zero' USING ERRCODE = '23514';
                    END IF;
                ELSIF (NEW."VirtualKeyGroupId", NEW."BindingId", NEW."BindingVersion", NEW."WalletId",
                        NEW."ExternalGroupId", NEW."Environment", NEW."ServiceId", NEW."OpeningBalance",
                        NEW."OpeningSequence", NEW."CreatedAt")
                    IS DISTINCT FROM
                      (OLD."VirtualKeyGroupId", OLD."BindingId", OLD."BindingVersion", OLD."WalletId",
                        OLD."ExternalGroupId", OLD."Environment", OLD."ServiceId", OLD."OpeningBalance",
                        OLD."OpeningSequence", OLD."CreatedAt")
                    OR NEW."WalletSequence" - OLD."WalletSequence" NOT BETWEEN 0 AND 1
                    OR NEW."HealthSequence" < OLD."HealthSequence"
                    OR (NEW."WalletSequence" <> OLD."WalletSequence" AND NEW."AdmissionUntil" IS NOT NULL)
                    OR (NEW."HealthSequence" = OLD."HealthSequence" AND NEW."AdmissionUntil" IS NOT NULL
                        AND NEW."AdmissionUntil" IS DISTINCT FROM OLD."AdmissionUntil") THEN
                    RAISE EXCEPTION 'Invalid funding binding change' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $bind$;
            CREATE TRIGGER validate_funding_binding BEFORE INSERT OR UPDATE ON "FundingBindings"
                FOR EACH ROW EXECUTE FUNCTION conduit_bind_wallet();

            CREATE FUNCTION conduit_protect_funding_owner() RETURNS trigger LANGUAGE plpgsql AS $owner$
            BEGIN
                IF TG_OP = 'UPDATE' AND NEW."ExternalGroupId" IS NOT DISTINCT FROM OLD."ExternalGroupId" THEN
                    RETURN NEW;
                END IF;
                IF NEW."ExternalGroupId" IS NOT NULL THEN
                    PERFORM pg_advisory_xact_lock(hashtextextended(NEW."ExternalGroupId", 4157));
                END IF;
                IF EXISTS (SELECT 1 FROM "FundingBindings"
                        WHERE "VirtualKeyGroupId" = NEW."Id" OR "ExternalGroupId" = NEW."ExternalGroupId") THEN
                    RAISE EXCEPTION 'Bound wallet owner cannot be reassigned'
                        USING ERRCODE = '23514', CONSTRAINT = 'protect_funding_owner';
                END IF;
                RETURN NEW;
            END;
            $owner$;
            CREATE TRIGGER protect_funding_owner BEFORE INSERT OR UPDATE OF "ExternalGroupId" ON "VirtualKeyGroups"
                FOR EACH ROW EXECUTE FUNCTION conduit_protect_funding_owner();

            CREATE FUNCTION conduit_protect_funding_key() RETURNS trigger LANGUAGE plpgsql AS $key$
            BEGIN
                PERFORM 1 FROM "VirtualKeyGroups" WHERE "Id" IN (OLD."VirtualKeyGroupId", NEW."VirtualKeyGroupId")
                    ORDER BY "Id" FOR NO KEY UPDATE;
                IF EXISTS (SELECT 1 FROM "FundingBindings"
                        WHERE "VirtualKeyGroupId" IN (OLD."VirtualKeyGroupId", NEW."VirtualKeyGroupId")) THEN
                    RAISE EXCEPTION 'Cannot reassign a key to or from a bound group'
                        USING ERRCODE = '23514', CONSTRAINT = 'protect_funding_key';
                END IF;
                RETURN NEW;
            END;
            $key$;
            CREATE TRIGGER protect_funding_key BEFORE UPDATE OF "VirtualKeyGroupId" ON "VirtualKeys"
                FOR EACH ROW WHEN (OLD."VirtualKeyGroupId" IS DISTINCT FROM NEW."VirtualKeyGroupId")
                EXECUTE FUNCTION conduit_protect_funding_key();
            """);

        // Serialize the sequence under the same row lock as the debit or credit.
        // Allocation, immutable projection and balance change all roll back together.
        migrationBuilder.Sql("""
            CREATE FUNCTION conduit_export_group_posting() RETURNS trigger LANGUAGE plpgsql AS $posting$
            DECLARE
                previous_sequence bigint;
                previous_balance numeric;
                opening_sequence bigint;
                opening_balance numeric;
            BEGIN
                PERFORM 1 FROM "VirtualKeyGroups" WHERE "Id" = NEW."VirtualKeyGroupId" FOR NO KEY UPDATE;
                SELECT "Sequence", "BalanceAfter" INTO previous_sequence, previous_balance
                    FROM "GroupPostings" WHERE "VirtualKeyGroupId" = NEW."VirtualKeyGroupId"
                    ORDER BY "Sequence" DESC LIMIT 1;
                previous_sequence := COALESCE(previous_sequence, 0);
                SELECT "OpeningSequence", "OpeningBalance" INTO opening_sequence, opening_balance
                    FROM "FundingBindings" WHERE "VirtualKeyGroupId" = NEW."VirtualKeyGroupId";
                IF FOUND THEN
                    -- Only system funding or usage and verified usage corrections may
                    -- affect a bound wallet. A payment reversal is never refundable usage.
                    IF NEW."TransactionType" = 3 THEN
                        IF NOT EXISTS (
                            SELECT 1 FROM "VirtualKeyGroupTransactions" t
                            WHERE t."Id" = NEW."ReferenceId"::bigint AND t."VirtualKeyGroupId" = NEW."VirtualKeyGroupId"
                                AND t."TransactionType" = 2 AND COALESCE(t."IdempotencyKey", '') NOT LIKE 'funding:%') THEN
                            RAISE EXCEPTION 'Refund must reference a usage debit' USING ERRCODE = '23514';
                        END IF;
                    ELSIF NEW."TransactionType" NOT IN (1, 2) OR NEW."ReferenceType" NOT IN (2, 3) THEN
                        RAISE EXCEPTION 'Direct funding changes are forbidden for bound groups'
                            USING ERRCODE = '23514', CONSTRAINT = 'protect_funding_adjustment';
                    END IF;

                    IF previous_sequence = opening_sequence THEN
                        previous_balance := opening_balance;
                    END IF;
                    IF NEW."Amount" < 0 OR NEW."BalanceAfter" IS DISTINCT FROM
                            previous_balance + (CASE WHEN NEW."TransactionType" = 2 THEN -NEW."Amount" ELSE NEW."Amount" END) THEN
                        RAISE EXCEPTION 'Ledger balance chain mismatch' USING ERRCODE = '23514';
                    END IF;
                END IF;
                INSERT INTO "GroupPostings" (
                    "VirtualKeyGroupId", "Sequence", "TransactionId", "TransactionType", "Amount",
                    "BalanceAfter", "ReferenceType", "ReferenceId", "IdempotencyKey",
                    "BillingWindowStartUtc", "CreatedAt", "InitiatedBy", "Description")
                VALUES (NEW."VirtualKeyGroupId", previous_sequence + 1, NEW."Id", NEW."TransactionType", NEW."Amount",
                    NEW."BalanceAfter", NEW."ReferenceType", NEW."ReferenceId", NEW."IdempotencyKey",
                    NEW."BillingWindowStartUtc", NEW."CreatedAt", NEW."InitiatedBy", NEW."Description");
                RETURN NULL;
            END;
            $posting$;
            CREATE TRIGGER export_group_posting AFTER INSERT ON "VirtualKeyGroupTransactions"
                FOR EACH ROW EXECUTE FUNCTION conduit_export_group_posting();

            -- EF and Npgsql can flush the group and its ledger in different statement
            -- orders. Compare the final durable state at commit in either direction.
            CREATE FUNCTION conduit_verify_posted_balance() RETURNS trigger LANGUAGE plpgsql AS $balance$
            DECLARE
                group_id integer;
            BEGIN
                IF TG_TABLE_NAME = 'VirtualKeyGroups' THEN
                    group_id := NEW."Id";
                ELSE
                    group_id := NEW."VirtualKeyGroupId";
                END IF;
                IF EXISTS (
                    SELECT 1 FROM "FundingBindings" b JOIN "VirtualKeyGroups" g ON g."Id" = b."VirtualKeyGroupId"
                    WHERE b."VirtualKeyGroupId" = group_id AND g."Balance" <> COALESCE((
                        SELECT p."BalanceAfter" FROM "GroupPostings" p
                        WHERE p."VirtualKeyGroupId" = group_id AND p."Sequence" > b."OpeningSequence"
                        ORDER BY p."Sequence" DESC LIMIT 1), b."OpeningBalance")) THEN
                    RAISE EXCEPTION 'Balance must match committed postings' USING ERRCODE = '23514';
                END IF;
                RETURN NULL;
            END;
            $balance$;
            CREATE CONSTRAINT TRIGGER verify_group_balance AFTER UPDATE ON "VirtualKeyGroups"
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW WHEN (NEW."Balance" IS DISTINCT FROM OLD."Balance")
                EXECUTE FUNCTION conduit_verify_posted_balance();
            CREATE CONSTRAINT TRIGGER verify_posting_balance AFTER INSERT ON "GroupPostings"
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION conduit_verify_posted_balance();

            CREATE FUNCTION conduit_verify_receipt() RETURNS trigger LANGUAGE plpgsql AS $receipt$
            BEGIN
                IF TG_TABLE_NAME = 'FundingBindings' THEN
                    IF NOT EXISTS (SELECT 1 FROM "FundingReceipts" r
                            WHERE r."VirtualKeyGroupId" = NEW."VirtualKeyGroupId" AND r."WalletSequence" = NEW."WalletSequence") THEN
                        RAISE EXCEPTION 'Funding advance requires a receipt' USING ERRCODE = '23514';
                    END IF;
                ELSE
                    IF NOT EXISTS (
                        SELECT 1 FROM "FundingReceipts" r
                        JOIN "FundingBindings" b USING ("VirtualKeyGroupId")
                        JOIN "GroupPostings" p USING ("VirtualKeyGroupId", "TransactionId")
                        WHERE r."TransactionId" = NEW."TransactionId" AND r."WalletSequence" <= b."WalletSequence"
                            AND p."Sequence" > b."OpeningSequence" AND p."ReferenceType" = 3
                            AND p."IdempotencyKey" = 'funding:' || r."OperationId"
                            AND p."TransactionType" = CASE WHEN r."Amount" > 0 THEN 1 ELSE 2 END
                            AND p."Amount" = abs(r."Amount")) THEN
                        RAISE EXCEPTION 'Funding receipt and posting must match' USING ERRCODE = '23514';
                    END IF;
                END IF;
                RETURN NULL;
            END;
            $receipt$;
            CREATE CONSTRAINT TRIGGER verify_wallet_sequence AFTER UPDATE ON "FundingBindings"
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW WHEN (NEW."WalletSequence" <> OLD."WalletSequence")
                EXECUTE FUNCTION conduit_verify_receipt();
            CREATE CONSTRAINT TRIGGER verify_funding_receipt AFTER INSERT ON "FundingReceipts"
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION conduit_verify_receipt();
            CREATE CONSTRAINT TRIGGER verify_funding_posting AFTER INSERT ON "GroupPostings"
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW WHEN (NEW."IdempotencyKey" LIKE 'funding:%')
                EXECUTE FUNCTION conduit_verify_receipt();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Never silently discard a live binding, replay receipt or exported history.
        migrationBuilder.Sql("""
            LOCK TABLE "FundingBindings" IN ACCESS EXCLUSIVE MODE;
            DO $rollback$
            BEGIN
                IF EXISTS (SELECT 1 FROM "FundingBindings") THEN
                    RAISE EXCEPTION 'Preserve the schema while funding bindings exist' USING ERRCODE = '23514';
                END IF;
            END;
            $rollback$;
            DROP TRIGGER export_group_posting ON "VirtualKeyGroupTransactions";
            DROP TRIGGER verify_group_balance ON "VirtualKeyGroups";
            DROP TRIGGER protect_funding_owner ON "VirtualKeyGroups";
            DROP TRIGGER protect_funding_key ON "VirtualKeys";
            DROP TABLE "FundingReceipts", "FundingBindings", "GroupPostings";
            DROP FUNCTION conduit_verify_receipt(), conduit_verify_posted_balance(), conduit_export_group_posting(),
                conduit_protect_funding_key(), conduit_protect_funding_owner(), conduit_bind_wallet(), conduit_preserve_export();
            """);
    }
}
