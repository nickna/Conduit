using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConduitLLM.Configuration.Migrations;

/// <inheritdoc />
public partial class _20261221013457_EnforceMappingAliasUniqueness : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Keep validation and the index replacement in one transaction. An older
        // Admin instance must not be able to insert a collision between the two.
        migrationBuilder.Sql("""
            LOCK TABLE "ModelProviderMappings" IN ACCESS EXCLUSIVE MODE;
            DO $mapping_aliases$
            DECLARE
                conflicting_ids integer[];
            BEGIN
                SELECT array_agg("Id" ORDER BY "Id") INTO conflicting_ids
                FROM "ModelProviderMappings"
                GROUP BY upper("ModelAlias" COLLATE "und-x-icu") COLLATE "C", "ProviderId"
                HAVING count(*) > 1
                ORDER BY min("Id")
                LIMIT 1;

                IF FOUND THEN
                    RAISE EXCEPTION USING
                        ERRCODE = '23514',
                        MESSAGE = format('ModelProviderMappings IDs %s have the same case-insensitive alias and provider.', conflicting_ids),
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
