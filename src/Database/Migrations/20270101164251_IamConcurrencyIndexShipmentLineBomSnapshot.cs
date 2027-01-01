using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rmg.Database.Migrations
{
    /// <inheritdoc />
    public partial class IamConcurrencyIndexShipmentLineBomSnapshot : Migration
    {
        // Cycle 1 consolidation (2027-01-01): ONE migration for everything four branches each added
        // their own migrations for after 99991231235963_006_ShipmentFks: the xmin concurrency tokens
        // on app_user and invite, the app_user.verification_token_hash index, and the shipment_line
        // and production_bom_snapshot tables. Scaffolded from the last common migration to the merged
        // model. The two xmin AddColumn/DropColumn calls emit no DDL (xmin is a PostgreSQL system
        // column); they record the tokens in the model snapshot.

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "invite",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "app_user",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "production_bom_snapshot",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    production_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    source_bom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    material_id = table.Column<Guid>(type: "uuid", nullable: false),
                    qty_per_unit = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    uom_code = table.Column<string>(type: "text", nullable: false),
                    waste_pct = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    required_qty = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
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
                    table.PrimaryKey("PK_production_bom_snapshot", x => x.id);
                    table.CheckConstraint("ck_production_bom_snapshot_qty_per_unit", "qty_per_unit > 0");
                    table.CheckConstraint("ck_production_bom_snapshot_required_qty", "required_qty > 0");
                    table.ForeignKey(
                        name: "FK_production_bom_snapshot_production_order_tenant_id_producti~",
                        columns: x => new { x.tenant_id, x.production_order_id },
                        principalTable: "production_order",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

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
                name: "IX_app_user_verification_token_hash",
                table: "app_user",
                column: "verification_token_hash");

            migrationBuilder.CreateIndex(
                name: "IX_production_bom_snapshot_tenant_id_production_order_id_line_no",
                table: "production_bom_snapshot",
                columns: new[] { "tenant_id", "production_order_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_shipment_line_size",
                table: "shipment_line",
                columns: new[] { "tenant_id", "shipment_id", "order_line_id", "color_code", "size_code" },
                unique: true);

            // Restored by hand after the scaffold: shipment_line's cross-module composite FK (ruling
            // W2-b: no EF navigation across modules) is raw SQL, so the model diff cannot emit it.
            // It runs after CreateTable above. order_line's AK (tenant_id, id) has existed since
            // InitialCreate, so this holds in whatever order the history is applied.
            //   fk_shipment_line_order_line (tenant_id, order_line_id) -> order_line (tenant_id, id)
            migrationBuilder.Sql(
                "ALTER TABLE shipment_line ADD CONSTRAINT fk_shipment_line_order_line " +
                "FOREIGN KEY (tenant_id, order_line_id) REFERENCES order_line (tenant_id, id);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE shipment_line DROP CONSTRAINT fk_shipment_line_order_line;");

            migrationBuilder.DropTable(
                name: "production_bom_snapshot");

            migrationBuilder.DropTable(
                name: "shipment_line");

            migrationBuilder.DropIndex(
                name: "IX_app_user_verification_token_hash",
                table: "app_user");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "invite");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "app_user");
        }
    }
}
