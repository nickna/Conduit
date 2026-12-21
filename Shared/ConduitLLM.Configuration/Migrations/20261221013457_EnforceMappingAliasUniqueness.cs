using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConduitLLM.Configuration.Migrations;

/// <inheritdoc />
public partial class _20261221013457_EnforceMappingAliasUniqueness : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Stabilize both the aliases and their canonical model assignments until
        // the new index is in place. Gateway will route all providers under a key.
        migrationBuilder.Sql("""
            LOCK TABLE "ModelProviderMappings" IN ACCESS EXCLUSIVE MODE;
            LOCK TABLE "ModelIdentifiers" IN SHARE MODE;
            DO $mapping_aliases$
            DECLARE
                conflicting_ids integer[];
                conflict_reason text;
            BEGIN
                SELECT array_agg(m."Id" ORDER BY m."Id"),
                       CASE WHEN count(DISTINCT a."ModelId") > 1
                            THEN 'map the same case-insensitive alias to different canonical models'
                            ELSE 'repeat a provider for the same case-insensitive alias' END
                INTO conflicting_ids, conflict_reason
                FROM "ModelProviderMappings" m
                JOIN "ModelIdentifiers" a ON a."Id" = m."ModelProviderTypeAssociationId"
                GROUP BY upper(m."ModelAlias" COLLATE "und-x-icu") COLLATE "C"
                HAVING count(*) > count(DISTINCT m."ProviderId") OR count(DISTINCT a."ModelId") > 1
                ORDER BY min(m."Id")
                LIMIT 1;

                IF FOUND THEN
                    RAISE EXCEPTION USING
                        ERRCODE = '23514',
                        MESSAGE = format('ModelProviderMappings IDs %s %s.', conflicting_ids, conflict_reason),
                        HINT = 'Reconcile conflicting mappings, including disabled rows, before retrying. See scripts/migrations/README.md.';
                END IF;
            END;
            $mapping_aliases$;
            """);

        migrationBuilder.DropIndex(
            name: "IX_ModelProviderMappings_ModelAlias_ProviderId",
            table: "ModelProviderMappings");

        migrationBuilder.AddColumn<string>(
            name: "ModelAliasKey",
            table: "ModelProviderMappings",
            type: "text",
            nullable: true,
            computedColumnSql: "upper(\"ModelAlias\" COLLATE \"und-x-icu\")",
            stored: true,
            collation: "C");

        migrationBuilder.CreateIndex(
            name: "IX_ModelProviderMappings_ModelAlias_ProviderId",
            table: "ModelProviderMappings",
            columns: new[] { "ModelAliasKey", "ProviderId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ModelProviderMappings_ModelAlias_ProviderId",
            table: "ModelProviderMappings");

        migrationBuilder.DropColumn(
            name: "ModelAliasKey",
            table: "ModelProviderMappings");

        migrationBuilder.CreateIndex(
            name: "IX_ModelProviderMappings_ModelAlias_ProviderId",
            table: "ModelProviderMappings",
            columns: new[] { "ModelAlias", "ProviderId" },
            unique: true);
    }
}
