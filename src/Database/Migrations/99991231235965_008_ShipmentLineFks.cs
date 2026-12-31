using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rmg.Database.Migrations;

// Shipment pack list's cross-module composite FK (ruling W2-b: no EF navigation across modules) as
// raw SQL, kept out of the scaffolded ShipmentLineTable in a hand-written migration that always
// sorts after it — dotnet ef will never touch or duplicate this file (ShipmentFks precedent).
//   fk_shipment_line_order_line (tenant_id, order_line_id) → order_line (tenant_id, id)
[DbContext(typeof(RmgDbContext))]
[Migration("99991231235965_008_ShipmentLineFks")]
public sealed class ShipmentLineFks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "ALTER TABLE shipment_line ADD CONSTRAINT fk_shipment_line_order_line " +
            "FOREIGN KEY (tenant_id, order_line_id) REFERENCES order_line (tenant_id, id);");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE shipment_line DROP CONSTRAINT fk_shipment_line_order_line;");
    }
}
