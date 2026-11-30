using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rmg.Database.Migrations;

// Shipment's cross-module composite FK (ruling W2-b: no EF navigation across modules) as raw SQL,
// kept out of the scaffolded ShipmentTables in a hand-written migration that always sorts after it —
// dotnet ef will never touch or duplicate this file (ProductionFks precedent).
//   fk_shipment_customer_order (tenant_id, customer_order_id) → customer_order (tenant_id, id)
[DbContext(typeof(RmgDbContext))]
[Migration("99991231235963_006_ShipmentFks")]
public sealed class ShipmentFks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "ALTER TABLE shipment ADD CONSTRAINT fk_shipment_customer_order " +
            "FOREIGN KEY (tenant_id, customer_order_id) REFERENCES customer_order (tenant_id, id);");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE shipment DROP CONSTRAINT fk_shipment_customer_order;");
    }
}
