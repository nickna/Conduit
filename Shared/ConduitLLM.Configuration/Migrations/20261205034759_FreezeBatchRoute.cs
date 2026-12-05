using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConduitLLM.Configuration.Migrations;

/// <inheritdoc />
public partial class _20261205034759_FreezeBatchRoute : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AccountFingerprint",
            table: "BatchJobs",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DefaultOutputTokens",
            table: "BatchJobs",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "MaximumOutputTokens",
            table: "BatchJobs",
            type: "integer",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_BatchJobs_RouteSnapshot",
            table: "BatchJobs",
            sql: "(\"AccountFingerprint\" IS NULL AND \"MaximumOutputTokens\" IS NULL AND \"DefaultOutputTokens\" IS NULL) OR (\"AccountFingerprint\" IS NOT NULL AND \"AccountFingerprint\" ~ '^[0-9A-Fa-f]{64}$' AND \"MaximumOutputTokens\" IS NOT NULL AND \"DefaultOutputTokens\" IS NOT NULL AND \"DefaultOutputTokens\" BETWEEN 1 AND \"MaximumOutputTokens\")");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_BatchJobs_RouteSnapshot",
            table: "BatchJobs");

        migrationBuilder.DropColumn(
            name: "AccountFingerprint",
            table: "BatchJobs");

        migrationBuilder.DropColumn(
            name: "DefaultOutputTokens",
            table: "BatchJobs");

        migrationBuilder.DropColumn(
            name: "MaximumOutputTokens",
            table: "BatchJobs");
    }
}
