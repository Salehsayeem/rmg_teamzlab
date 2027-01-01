using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rmg.Database.Migrations
{
    /// <inheritdoc />
    public partial class ProductionBomSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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

            migrationBuilder.CreateIndex(
                name: "IX_production_bom_snapshot_tenant_id_production_order_id_line_no",
                table: "production_bom_snapshot",
                columns: new[] { "tenant_id", "production_order_id", "line_no" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "production_bom_snapshot");
        }
    }
}
