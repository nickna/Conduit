using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConduitLLM.Configuration.Migrations;

/// <inheritdoc />
public partial class _20261204080802_AddInferenceBatches : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BatchFiles",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false, collation: "C"),
                VirtualKeyId = table.Column<int>(type: "integer", nullable: false),
                Purpose = table.Column<int>(type: "integer", nullable: false),
                ObjectKey = table.Column<string>(type: "text", nullable: false),
                FileName = table.Column<string>(type: "text", nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BatchFiles", x => x.Id);
                table.UniqueConstraint("AK_BatchFiles_VirtualKeyId_Id", x => new { x.VirtualKeyId, x.Id });
                table.CheckConstraint("CK_BatchFiles_Purpose", "\"Purpose\" BETWEEN 0 AND 2");
                table.CheckConstraint("CK_BatchFiles_SizeBytes", "\"SizeBytes\" >= 0");
            });

        migrationBuilder.CreateTable(
            name: "BatchJobs",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false, collation: "C"),
                VirtualKeyId = table.Column<int>(type: "integer", nullable: false),
                VirtualKeyGroupId = table.Column<int>(type: "integer", nullable: false),
                InputFileId = table.Column<string>(type: "text", nullable: false, collation: "C"),
                OutputFileId = table.Column<string>(type: "text", nullable: true, collation: "C"),
                ErrorFileId = table.Column<string>(type: "text", nullable: true, collation: "C"),
                ModelAlias = table.Column<string>(type: "text", nullable: false),
                MappingId = table.Column<int>(type: "integer", nullable: false),
                ProviderId = table.Column<int>(type: "integer", nullable: false),
                ProviderType = table.Column<int>(type: "integer", nullable: false),
                ProviderAccountGroup = table.Column<short>(type: "smallint", nullable: false),
                ProviderKeyCredentialId = table.Column<int>(type: "integer", nullable: false),
                ProviderModel = table.Column<string>(type: "text", nullable: false),
                Endpoint = table.Column<string>(type: "text", nullable: false),
                CompletionWindow = table.Column<string>(type: "text", nullable: false),
                PricingJson = table.Column<string>(type: "jsonb", nullable: false),
                BillingRequestId = table.Column<string>(type: "text", nullable: false),
                ProviderInputFileId = table.Column<string>(type: "text", nullable: true),
                ProviderJobId = table.Column<string>(type: "text", nullable: true),
                ProviderOutputFileId = table.Column<string>(type: "text", nullable: true),
                ProviderErrorFileId = table.Column<string>(type: "text", nullable: true),
                State = table.Column<int>(type: "integer", nullable: false),
                Settlement = table.Column<int>(type: "integer", nullable: false),
                ReservedAmount = table.Column<decimal>(type: "numeric", nullable: false),
                SettledAmount = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                BilledAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                TotalCount = table.Column<int>(type: "integer", nullable: false),
                CompletedCount = table.Column<int>(type: "integer", nullable: false),
                FailedCount = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancellationRequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                NextActionAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                LeaseOwner = table.Column<string>(type: "text", nullable: true),
                LeaseToken = table.Column<Guid>(type: "uuid", nullable: true),
                LeaseExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BatchJobs", x => x.Id);
                table.CheckConstraint("CK_BatchJobs_AccountGroup", "\"ProviderAccountGroup\" BETWEEN 0 AND 32");
                table.CheckConstraint("CK_BatchJobs_Amounts", "\"ReservedAmount\" >= 0 AND \"SettledAmount\" >= 0");
                table.CheckConstraint("CK_BatchJobs_Counts", "\"CompletedCount\" >= 0 AND \"FailedCount\" >= 0 AND \"CompletedCount\" + \"FailedCount\" <= \"TotalCount\"");
                table.CheckConstraint("CK_BatchJobs_Lease", "(\"LeaseOwner\" IS NULL AND \"LeaseToken\" IS NULL AND \"LeaseExpiresAt\" IS NULL) OR (\"LeaseOwner\" IS NOT NULL AND \"LeaseToken\" IS NOT NULL AND \"LeaseExpiresAt\" IS NOT NULL)");
                table.CheckConstraint("CK_BatchJobs_Pricing", "jsonb_typeof(\"PricingJson\") = 'object'");
                table.CheckConstraint("CK_BatchJobs_Settlement", "\"Settlement\" BETWEEN 0 AND 3");
                table.CheckConstraint("CK_BatchJobs_State", "\"State\" BETWEEN 0 AND 8");
                table.ForeignKey(
                    name: "FK_BatchJobs_BatchFiles_VirtualKeyId_ErrorFileId",
                    columns: x => new { x.VirtualKeyId, x.ErrorFileId },
                    principalTable: "BatchFiles",
                    principalColumns: new[] { "VirtualKeyId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BatchJobs_BatchFiles_VirtualKeyId_InputFileId",
                    columns: x => new { x.VirtualKeyId, x.InputFileId },
                    principalTable: "BatchFiles",
                    principalColumns: new[] { "VirtualKeyId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BatchJobs_BatchFiles_VirtualKeyId_OutputFileId",
                    columns: x => new { x.VirtualKeyId, x.OutputFileId },
                    principalTable: "BatchFiles",
                    principalColumns: new[] { "VirtualKeyId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "BatchItems",
            columns: table => new
            {
                JobId = table.Column<string>(type: "text", nullable: false, collation: "C"),
                CustomId = table.Column<string>(type: "text", nullable: false, collation: "C"),
                LineNumber = table.Column<int>(type: "integer", nullable: false),
                Outcome = table.Column<int>(type: "integer", nullable: false),
                UsageJson = table.Column<string>(type: "jsonb", nullable: true),
                Cost = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                RequestLogId = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BatchItems", x => new { x.JobId, x.CustomId });
                table.CheckConstraint("CK_BatchItems_Cost", "\"Cost\" >= 0");
                table.CheckConstraint("CK_BatchItems_LineNumber", "\"LineNumber\" > 0");
                table.CheckConstraint("CK_BatchItems_Outcome", "\"Outcome\" BETWEEN 0 AND 4");
                table.CheckConstraint("CK_BatchItems_Usage", "jsonb_typeof(\"UsageJson\") = 'object'");
                table.ForeignKey(
                    name: "FK_BatchItems_BatchJobs_JobId",
                    column: x => x.JobId,
                    principalTable: "BatchJobs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BatchFiles_ExpiresAt_Id",
            table: "BatchFiles",
            columns: new[] { "ExpiresAt", "Id" },
            filter: "\"DeletedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_BatchFiles_ObjectKey",
            table: "BatchFiles",
            column: "ObjectKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_BatchFiles_VirtualKeyId_CreatedAt_Id",
            table: "BatchFiles",
            columns: new[] { "VirtualKeyId", "CreatedAt", "Id" },
            filter: "\"DeletedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_BatchItems_JobId_LineNumber",
            table: "BatchItems",
            columns: new[] { "JobId", "LineNumber" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_BatchItems_RequestLogId",
            table: "BatchItems",
            column: "RequestLogId",
            unique: true,
            filter: "\"RequestLogId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_BatchJobs_BillingRequestId",
            table: "BatchJobs",
            column: "BillingRequestId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_BatchJobs_NextActionAt_Id",
            table: "BatchJobs",
            columns: new[] { "NextActionAt", "Id" },
            filter: "\"NextActionAt\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_BatchJobs_ProviderId_ProviderKeyCredentialId_ProviderJobId",
            table: "BatchJobs",
            columns: new[] { "ProviderId", "ProviderKeyCredentialId", "ProviderJobId" },
            unique: true,
            filter: "\"ProviderJobId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_BatchJobs_UpdatedAt_Id",
            table: "BatchJobs",
            columns: new[] { "UpdatedAt", "Id" },
            filter: "\"State\" = 8 OR \"Settlement\" = 3");

        migrationBuilder.CreateIndex(
            name: "IX_BatchJobs_VirtualKeyId_CreatedAt_Id",
            table: "BatchJobs",
            columns: new[] { "VirtualKeyId", "CreatedAt", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_BatchJobs_VirtualKeyId_ErrorFileId",
            table: "BatchJobs",
            columns: new[] { "VirtualKeyId", "ErrorFileId" });

        migrationBuilder.CreateIndex(
            name: "IX_BatchJobs_VirtualKeyId_InputFileId",
            table: "BatchJobs",
            columns: new[] { "VirtualKeyId", "InputFileId" });

        migrationBuilder.CreateIndex(
            name: "IX_BatchJobs_VirtualKeyId_OutputFileId",
            table: "BatchJobs",
            columns: new[] { "VirtualKeyId", "OutputFileId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BatchItems");

        migrationBuilder.DropTable(
            name: "BatchJobs");

        migrationBuilder.DropTable(
            name: "BatchFiles");
    }
}
