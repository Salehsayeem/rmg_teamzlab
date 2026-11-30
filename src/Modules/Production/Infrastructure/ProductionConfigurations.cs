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
