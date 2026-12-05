using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConduitLLM.Configuration.Migrations;

/// <inheritdoc />
public partial class _20261205045255_ProtectBatchBilling : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "BillingVirtualKeyGroupId",
            table: "RequestLogs",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "BatchBillingOwners",
            columns: table => new
            {
                JobId = table.Column<string>(type: "text", nullable: false, collation: "C"),
                VirtualKeyId = table.Column<int>(type: "integer", nullable: false),
                VirtualKeyGroupId = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BatchBillingOwners", x => x.JobId);
                table.ForeignKey(
                    name: "FK_BatchBillingOwners_BatchJobs_JobId",
                    column: x => x.JobId,
                    principalTable: "BatchJobs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_BatchBillingOwners_Group",
                    column: x => x.VirtualKeyGroupId,
                    principalTable: "VirtualKeyGroups",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BatchBillingOwners_Key",
                    column: x => x.VirtualKeyId,
                    principalTable: "VirtualKeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RequestLogs_BillingVirtualKeyGroupId",
            table: "RequestLogs",
            column: "BillingVirtualKeyGroupId");

        migrationBuilder.CreateIndex(
            name: "IX_BatchBillingOwners_VirtualKeyGroupId",
            table: "BatchBillingOwners",
            column: "VirtualKeyGroupId");

        migrationBuilder.CreateIndex(
            name: "IX_BatchBillingOwners_VirtualKeyId",
            table: "BatchBillingOwners",
            column: "VirtualKeyId");

        migrationBuilder.AddForeignKey(
            name: "FK_RequestLogs_BillingGroup",
            table: "RequestLogs",
            column: "BillingVirtualKeyGroupId",
            principalTable: "VirtualKeyGroups",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        // Older jobs already carry both original IDs. Never infer the group
        // from current membership. Preserve unresolved evidence for an operator
        // when either historical identity disappeared before protection existed.
        migrationBuilder.Sql("""
            LOCK TABLE "BatchJobs" IN SHARE ROW EXCLUSIVE MODE;
            INSERT INTO "BatchBillingOwners" ("JobId", "VirtualKeyId", "VirtualKeyGroupId")
            SELECT j."Id", j."VirtualKeyId", j."VirtualKeyGroupId"
            FROM "BatchJobs" j
            JOIN "VirtualKeys" k ON k."Id" = j."VirtualKeyId"
            JOIN "VirtualKeyGroups" g ON g."Id" = j."VirtualKeyGroupId"
            WHERE j."Settlement" <> 2;

            UPDATE "BatchJobs" j SET
                "State" = CASE WHEN "CompletedAt" IS NULL THEN 8 ELSE "State" END,
                "Settlement" = CASE WHEN "CompletedAt" IS NULL THEN "Settlement" ELSE 3 END,
                "NextActionAt" = NULL, "LeaseOwner" = NULL, "LeaseToken" = NULL, "LeaseExpiresAt" = NULL,
                "UpdatedAt" = now()
            WHERE j."Settlement" <> 2 AND NOT EXISTS
                (SELECT 1 FROM "BatchBillingOwners" o WHERE o."JobId" = j."Id");
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_RequestLogs_BillingGroup",
            table: "RequestLogs");

        migrationBuilder.DropTable(
            name: "BatchBillingOwners");

        migrationBuilder.DropIndex(
            name: "IX_RequestLogs_BillingVirtualKeyGroupId",
            table: "RequestLogs");

        migrationBuilder.DropColumn(
            name: "BillingVirtualKeyGroupId",
            table: "RequestLogs");
    }
}
