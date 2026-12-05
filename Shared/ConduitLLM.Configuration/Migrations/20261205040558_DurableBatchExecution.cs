using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConduitLLM.Configuration.Migrations;

/// <inheritdoc />
public partial class _20261205040558_DurableBatchExecution : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "IdempotencyKeyHash",
            table: "BatchJobs",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true,
            collation: "C");

        migrationBuilder.AddColumn<string>(
            name: "MetadataJson",
            table: "BatchJobs",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PayloadHash",
            table: "BatchJobs",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ProgressJson",
            table: "BatchJobs",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ResultDigest",
            table: "BatchItems",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "BatchProviderThrottles",
            columns: table => new
            {
                ProviderId = table.Column<int>(type: "integer", nullable: false),
                NextAllowedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BatchProviderThrottles", x => x.ProviderId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BatchJobs_ProviderId_State",
            table: "BatchJobs",
            columns: new[] { "ProviderId", "State" },
            filter: "\"State\" IN (1, 2, 8)");

        migrationBuilder.CreateIndex(
            name: "IX_BatchJobs_VirtualKeyId_IdempotencyKeyHash",
            table: "BatchJobs",
            columns: new[] { "VirtualKeyId", "IdempotencyKeyHash" },
            unique: true,
            filter: "\"IdempotencyKeyHash\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "CK_BatchJobs_Idempotency",
            table: "BatchJobs",
            sql: "\"IdempotencyKeyHash\" IS NULL OR \"PayloadHash\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BatchProviderThrottles");

        migrationBuilder.DropIndex(
            name: "IX_BatchJobs_ProviderId_State",
            table: "BatchJobs");

        migrationBuilder.DropIndex(
            name: "IX_BatchJobs_VirtualKeyId_IdempotencyKeyHash",
            table: "BatchJobs");

        migrationBuilder.DropCheckConstraint(
            name: "CK_BatchJobs_Idempotency",
            table: "BatchJobs");

        migrationBuilder.DropColumn(
            name: "IdempotencyKeyHash",
            table: "BatchJobs");

        migrationBuilder.DropColumn(
            name: "MetadataJson",
            table: "BatchJobs");

        migrationBuilder.DropColumn(
            name: "PayloadHash",
            table: "BatchJobs");

        migrationBuilder.DropColumn(
            name: "ProgressJson",
            table: "BatchJobs");

        migrationBuilder.DropColumn(
            name: "ResultDigest",
            table: "BatchItems");
    }
}
