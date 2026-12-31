using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rmg.Database.Migrations
{
    /// <inheritdoc />
    public partial class ShipmentLineTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "shipment_line",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    order_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    color_code = table.Column<string>(type: "text", nullable: false),
                    size_code = table.Column<string>(type: "text", nullable: false),
                    cartons = table.Column<int>(type: "integer", nullable: false),
                    units_per_carton = table.Column<int>(type: "integer", nullable: false),
                    qty = table.Column<decimal>(type: "numeric(18,0)", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "text", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shipment_line", x => x.id);
                    table.CheckConstraint("ck_shipment_line_cartons", "cartons > 0");
                    table.CheckConstraint("ck_shipment_line_qty", "qty > 0");
                    table.CheckConstraint("ck_shipment_line_qty_derived", "qty = cartons::numeric * units_per_carton");
                    table.CheckConstraint("ck_shipment_line_units", "units_per_carton > 0");
                    table.ForeignKey(
                        name: "FK_shipment_line_shipment_tenant_id_shipment_id",
                        columns: x => new { x.tenant_id, x.shipment_id },
                        principalTable: "shipment",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ux_shipment_line_size",
                table: "shipment_line",
                columns: new[] { "tenant_id", "shipment_id", "order_line_id", "color_code", "size_code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "shipment_line");
        }
    }
}
