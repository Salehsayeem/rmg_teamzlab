using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rmg.Database.Migrations;

// Costing's cross-module composite FKs (ruling W2-b: no EF navigation across modules) as raw SQL,
// kept out of the scaffolded CostingTables in a hand-written migration that always sorts after it —
// dotnet ef will never touch or duplicate this file (CrossModuleFks precedent).
//   fk_costing_sheet_style_version (tenant_id, style_version_id) → style_version (tenant_id, id)
//   fk_costing_line_material       (tenant_id, material_id)      → material (tenant_id, id)
//   fk_costing_line_uom            (uom_code)                    → uom (code), global reference data
[DbContext(typeof(RmgDbContext))]
[Migration("99991231235960_003_CostingFks")]
public sealed class CostingFks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "ALTER TABLE costing_sheet ADD CONSTRAINT fk_costing_sheet_style_version " +
            "FOREIGN KEY (tenant_id, style_version_id) REFERENCES style_version (tenant_id, id);");
        migrationBuilder.Sql(
            "ALTER TABLE costing_line ADD CONSTRAINT fk_costing_line_material " +
            "FOREIGN KEY (tenant_id, material_id) REFERENCES material (tenant_id, id);");
        migrationBuilder.Sql(
            "ALTER TABLE costing_line ADD CONSTRAINT fk_costing_line_uom " +
            "FOREIGN KEY (uom_code) REFERENCES uom (code);");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE costing_line DROP CONSTRAINT fk_costing_line_uom;");
        migrationBuilder.Sql("ALTER TABLE costing_line DROP CONSTRAINT fk_costing_line_material;");
        migrationBuilder.Sql("ALTER TABLE costing_sheet DROP CONSTRAINT fk_costing_sheet_style_version;");
    }
}
