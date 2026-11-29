using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rmg.Database.Migrations;

// Two things the EF model cannot express (ruling W2-b + migration-only reference data), kept out of
// the scaffolded InitialCreate in a hand-written migration that always sorts after it — dotnet ef
// will never touch or duplicate this file.
// 1. Global UOM catalogue (PC, KG, M, YD, M2, DOZ) — codes asserted by PdmEndpointTests.
// 2. Cross-module composite FKs (style→buyer, order→buyer/style/style_version) as raw SQL.
[DbContext(typeof(RmgDbContext))]
[Migration("99991231235959_002_CrossModuleFks")]
public sealed class CrossModuleFks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "INSERT INTO uom (code, name) VALUES " +
            "('PC', 'Piece'), ('KG', 'Kilogram'), ('M', 'Meter'), " +
            "('YD', 'Yard'), ('M2', 'Square Meter'), ('DOZ', 'Dozen');");

        migrationBuilder.Sql(
            "ALTER TABLE style ADD CONSTRAINT fk_style_buyer " +
            "FOREIGN KEY (tenant_id, buyer_id) REFERENCES buyer (tenant_id, id);");
        migrationBuilder.Sql(
            "ALTER TABLE customer_order ADD CONSTRAINT fk_customer_order_buyer " +
            "FOREIGN KEY (tenant_id, buyer_id) REFERENCES buyer (tenant_id, id);");
        migrationBuilder.Sql(
            "ALTER TABLE order_line ADD CONSTRAINT fk_order_line_style " +
            "FOREIGN KEY (tenant_id, style_id) REFERENCES style (tenant_id, id);");
        migrationBuilder.Sql(
            "ALTER TABLE order_line ADD CONSTRAINT fk_order_line_style_version " +
            "FOREIGN KEY (tenant_id, style_version_id) REFERENCES style_version (tenant_id, id);");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE order_line DROP CONSTRAINT fk_order_line_style_version;");
        migrationBuilder.Sql("ALTER TABLE order_line DROP CONSTRAINT fk_order_line_style;");
        migrationBuilder.Sql("ALTER TABLE customer_order DROP CONSTRAINT fk_customer_order_buyer;");
        migrationBuilder.Sql("ALTER TABLE style DROP CONSTRAINT fk_style_buyer;");
        migrationBuilder.Sql("DELETE FROM uom WHERE code IN ('PC', 'KG', 'M', 'YD', 'M2', 'DOZ');");
    }
}
