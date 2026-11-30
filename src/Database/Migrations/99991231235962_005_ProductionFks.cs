using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rmg.Database.Migrations;

// Production's cross-module composite FK (ruling W2-b: no EF navigation across modules) as raw SQL,
// kept out of the scaffolded ProductionTables in a hand-written migration that always sorts after it —
// dotnet ef will never touch or duplicate this file (SamplingFks precedent).
//   fk_production_order_style_version (tenant_id, style_version_id) → style_version (tenant_id, id)
[DbContext(typeof(RmgDbContext))]
[Migration("99991231235962_005_ProductionFks")]
public sealed class ProductionFks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "ALTER TABLE production_order ADD CONSTRAINT fk_production_order_style_version " +
            "FOREIGN KEY (tenant_id, style_version_id) REFERENCES style_version (tenant_id, id);");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE production_order DROP CONSTRAINT fk_production_order_style_version;");
    }
}
