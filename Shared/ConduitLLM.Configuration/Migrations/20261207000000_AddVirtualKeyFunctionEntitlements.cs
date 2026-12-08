using ConduitLLM.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConduitLLM.Configuration.Migrations;

/// <inheritdoc />
[DbContext(typeof(ConduitDbContext))]
[Migration("20261207000000_AddVirtualKeyFunctionEntitlements")]
public partial class _20261207000000_AddVirtualKeyFunctionEntitlements : Migration
{
    /// <inheritdoc />
    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    {
        _20261205045255_ProtectBatchBilling.BuildTargetModelCore(modelBuilder);
        modelBuilder.Entity("ConduitLLM.Configuration.Entities.VirtualKey", entity =>
        {
            entity.Property<string>("AllowedFunctionConfigurationIds")
                .HasColumnType("text");
        });
    }

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AllowedFunctionConfigurationIds",
            table: "VirtualKeys",
            type: "text",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AllowedFunctionConfigurationIds",
            table: "VirtualKeys");
    }
}
