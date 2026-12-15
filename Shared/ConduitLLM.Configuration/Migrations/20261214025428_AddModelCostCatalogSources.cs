using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConduitLLM.Configuration.Migrations;

/// <inheritdoc />
public partial class _20261214025428_AddModelCostCatalogSources : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ModelCostCatalogSources",
            columns: table => new
            {
                AssociationId = table.Column<int>(type: "integer", nullable: false),
                ModelCostId = table.Column<int>(type: "integer", nullable: false),
                Provider = table.Column<string>(type: "text", nullable: false),
                Identifier = table.Column<string>(type: "text", nullable: false),
                CatalogVersion = table.Column<string>(type: "text", nullable: false),
                Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ModelCostCatalogSources", x => x.AssociationId);
                table.ForeignKey(
                    name: "FK_ModelCostCatalogSources_ModelCosts_ModelCostId",
                    column: x => x.ModelCostId,
                    principalTable: "ModelCosts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ModelCostCatalogSources_ModelIdentifiers_AssociationId",
                    column: x => x.AssociationId,
                    principalTable: "ModelIdentifiers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ModelCostCatalogSources_ModelCostId",
            table: "ModelCostCatalogSources",
            column: "ModelCostId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ModelCostCatalogSources");
    }
}
