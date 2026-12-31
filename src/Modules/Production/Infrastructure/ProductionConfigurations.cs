using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.Production.Domain;

namespace Rmg.Modules.Production.Infrastructure;

// production_order — mirrors SamplingRoundConfiguration's discipline. The cross-module FK to
// style_version is raw SQL in the hand-written 005_ProductionFks migration (ruling W2-b: no EF
// navigation across modules), so only the tenant-scoped unique (tenant_id, code) and the
// (tenant_id, id) alternate key are declared here. PlannedQty is numeric(18,0) whole units
// (plan constraint) — > 0 is the ck_production_order_qty CHECK plus the service field gate.
// facility_id is stored + echoed only: no FK and no query scoping in the pilot (R-ENG-7 — the
// documented limitation on the controller; facility scoping arrives with floor execution).
public sealed class ProductionOrderConfiguration : TenantEntityConfiguration<ProductionOrder>
{
    public override void Configure(EntityTypeBuilder<ProductionOrder> b)
    {
        base.Configure(b);
        b.ToTable("production_order", tb =>
        {
            tb.HasCheckConstraint("ck_production_order_status", "status IN ('Draft', 'Released')");
            tb.HasCheckConstraint("ck_production_order_qty", "planned_qty > 0");
        });
        b.Property(x => x.Code).HasColumnName("code");
        b.Property(x => x.StyleVersionId).HasColumnName("style_version_id");
        b.Property(x => x.FacilityId).HasColumnName("facility_id");
        b.Property(x => x.PlannedQty).HasColumnName("planned_qty").HasColumnType("numeric(18,0)");
        b.Property(x => x.OrderDate).HasColumnName("order_date");
        b.Property(x => x.DueDate).HasColumnName("due_date");
        b.Property(x => x.Status).HasColumnName("status");
        b.Property(x => x.ReleasedAtUtc).HasColumnName("released_at_utc");
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
    }
}

// production_bom_snapshot — the material list a release captured, one row per BOM line (the
// costing_sheet/costing_line child-table pattern). Its composite FK to production_order is
// same-module, so it is EF-declared against the order's (tenant_id, id) alternate key and scaffolded
// with the table — no hand-written FK migration. source_bom_id and material_id point into pdm and
// stay stored references (ruling W2-b): they come from the BOM's own lines at the capture and are
// joined by raw SQL on the read.
public sealed class ProductionBomSnapshotConfiguration : TenantEntityConfiguration<ProductionBomSnapshot>
{
    // Pinned by name: ProductionRepository.SaveAsync tells a losing concurrent release apart by it.
    public const string UniqueIndex = "IX_production_bom_snapshot_tenant_id_production_order_id_line_no";

    public override void Configure(EntityTypeBuilder<ProductionBomSnapshot> b)
    {
        base.Configure(b);
        b.ToTable("production_bom_snapshot", tb =>
        {
            tb.HasCheckConstraint("ck_production_bom_snapshot_qty_per_unit", "qty_per_unit > 0");
            tb.HasCheckConstraint("ck_production_bom_snapshot_required_qty", "required_qty > 0");
        });
        b.Property(x => x.ProductionOrderId).HasColumnName("production_order_id");
        b.Property(x => x.LineNo).HasColumnName("line_no");
        b.Property(x => x.SourceBomId).HasColumnName("source_bom_id");
        b.Property(x => x.MaterialId).HasColumnName("material_id");
        b.Property(x => x.QtyPerUnit).HasColumnName("qty_per_unit").HasColumnType("numeric(18,4)");
        b.Property(x => x.UomCode).HasColumnName("uom_code");
        b.Property(x => x.WastePct).HasColumnName("waste_pct").HasColumnType("numeric(5,2)");
        b.Property(x => x.RequiredQty).HasColumnName("required_qty").HasColumnType("numeric(18,4)");
        // One capture per order: a release writes each line number once, so a second release racing
        // the first trips this index.
        b.HasIndex(x => new { x.TenantId, x.ProductionOrderId, x.LineNo }).IsUnique().HasDatabaseName(UniqueIndex);
        b.HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ProductionOrderId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id });
    }
}
