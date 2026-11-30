using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rmg.Database.Migrations
{
    /// <inheritdoc />
    public partial class CostingTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "costing_sheet",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "text", nullable: false),
                    style_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "text", nullable: false),
                    quoted_price = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    overhead_pct = table.Column<decimal>(type: "numeric(5,2)", nullable: false, defaultValue: 0m),
                    commission_pct = table.Column<decimal>(type: "numeric(5,2)", nullable: false, defaultValue: 0m),
                    status = table.Column<string>(type: "text", nullable: false),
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
                    table.PrimaryKey("PK_costing_sheet", x => x.id);
                    table.UniqueConstraint("AK_costing_sheet_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_costing_sheet_money", "quoted_price >= 0 AND overhead_pct >= 0 AND overhead_pct <= 100 AND commission_pct >= 0 AND commission_pct <= 100");
                    table.CheckConstraint("ck_costing_sheet_status", "status IN ('Draft', 'Submitted', 'Approved')");
                });

            migrationBuilder.CreateTable(
                name: "costing_line",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    costing_sheet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    cost_head = table.Column<string>(type: "text", nullable: false),
                    material_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    sam_minutes = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    qty = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    uom_code = table.Column<string>(type: "text", nullable: true),
                    rate = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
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
                    table.PrimaryKey("PK_costing_line", x => x.id);
                    table.CheckConstraint("ck_costing_line_amount", "amount >= 0");
                    table.CheckConstraint("ck_costing_line_head", "cost_head IN ('Material', 'Labor', 'Other')");
                    table.CheckConstraint("ck_costing_line_qty", "qty IS NULL OR qty > 0");
                    table.CheckConstraint("ck_costing_line_rate", "rate >= 0");
                    table.CheckConstraint("ck_costing_line_sam", "sam_minutes IS NULL OR sam_minutes > 0");
                    table.ForeignKey(
                        name: "FK_costing_line_costing_sheet_tenant_id_costing_sheet_id",
                        columns: x => new { x.tenant_id, x.costing_sheet_id },
                        principalTable: "costing_sheet",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_costing_line_tenant_id_costing_sheet_id",
                table: "costing_line",
                columns: new[] { "tenant_id", "costing_sheet_id" });

            migrationBuilder.CreateIndex(
                name: "IX_costing_sheet_tenant_id_code",
                table: "costing_sheet",
                columns: new[] { "tenant_id", "code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "costing_line");

            migrationBuilder.DropTable(
                name: "costing_sheet");
        }
    }
}
