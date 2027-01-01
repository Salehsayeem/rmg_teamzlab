using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.Shipment.Domain;
// NOTE: the module segment and the aggregate share the name "Shipment" — inside the file-scoped
// Rmg.Modules.Shipment.* namespaces a bare Shipment binds to the child namespace, so the entity is
// always spelled Rmg.Modules.Shipment.Domain.Shipment here.

namespace Rmg.Modules.Shipment.Infrastructure;

// shipment — mirrors ProductionOrderConfiguration's discipline. The cross-module composite FK to
// customer_order is raw SQL in the hand-written 006_ShipmentFks migration (ruling W2-b: no EF
// navigation across modules), so only the tenant-scoped unique (tenant_id, code) and the
// (tenant_id, id) alternate key are declared here. Cartons is a whole-unit int — > 0 is the
// ck_shipment_cartons CHECK plus the service field gate (R-SHP-5). facility_id is stored + echoed
// only: no FK and no query scoping in the pilot (R-SHP-7 — the documented limitation on the
// controller; facility scoping arrives with floor execution, like production's).
public sealed class ShipmentConfiguration : TenantEntityConfiguration<Rmg.Modules.Shipment.Domain.Shipment>
{
    public override void Configure(EntityTypeBuilder<Rmg.Modules.Shipment.Domain.Shipment> b)
    {
        base.Configure(b);
        b.ToTable("shipment", tb =>
        {
            tb.HasCheckConstraint("ck_shipment_status", "status IN ('Draft', 'Dispatched', 'Delivered')");
            tb.HasCheckConstraint("ck_shipment_cartons", "cartons > 0");
        });
        b.Property(x => x.Code).HasColumnName("code");
        b.Property(x => x.CustomerOrderId).HasColumnName("customer_order_id");
        b.Property(x => x.FacilityId).HasColumnName("facility_id");
        b.Property(x => x.Cartons).HasColumnName("cartons");
        b.Property(x => x.ShipmentDate).HasColumnName("shipment_date");
        b.Property(x => x.Carrier).HasColumnName("carrier");
        b.Property(x => x.ConsignmentNo).HasColumnName("consignment_no");
        b.Property(x => x.Status).HasColumnName("status");
        b.Property(x => x.DispatchedAtUtc).HasColumnName("dispatched_at_utc");
        b.Property(x => x.DeliveredAtUtc).HasColumnName("delivered_at_utc");
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
    }
}

// shipment_line — one packed size of a consignment's pack list (R-SHP-1, 2026-12-31). Only the
// same-module composite FK (shipment) is EF-declared, like costing_line → costing_sheet; the
// order_line reference is a raw-SQL FK in 20270101164251_IamConcurrencyIndexShipmentLineBomSnapshot
// and validated in the service. qty is derived (cartons × units per carton) and CHECKed as such —
// the product is cast to numeric so two large factors cannot overflow on their way to the
// numeric(18,0) column.
public sealed class ShipmentLineConfiguration : TenantEntityConfiguration<ShipmentLine>
{
    public override void Configure(EntityTypeBuilder<ShipmentLine> b)
    {
        base.Configure(b);
        b.ToTable("shipment_line", tb =>
        {
            tb.HasCheckConstraint("ck_shipment_line_cartons", "cartons > 0");
            tb.HasCheckConstraint("ck_shipment_line_units", "units_per_carton > 0");
            tb.HasCheckConstraint("ck_shipment_line_qty", "qty > 0");
            tb.HasCheckConstraint("ck_shipment_line_qty_derived", "qty = cartons::numeric * units_per_carton");
        });
        b.Property(x => x.ShipmentId).HasColumnName("shipment_id");
        b.Property(x => x.LineNo).HasColumnName("line_no");
        b.Property(x => x.OrderLineId).HasColumnName("order_line_id");
        b.Property(x => x.ColorCode).HasColumnName("color_code");
        b.Property(x => x.SizeCode).HasColumnName("size_code");
        b.Property(x => x.Cartons).HasColumnName("cartons");
        b.Property(x => x.UnitsPerCarton).HasColumnName("units_per_carton");
        b.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,0)");
        // One row per packed size on a shipment. The name is pinned: the conventional one runs
        // past PostgreSQL's 63-character identifier limit.
        b.HasIndex(x => new { x.TenantId, x.ShipmentId, x.OrderLineId, x.ColorCode, x.SizeCode })
            .IsUnique()
            .HasDatabaseName("ux_shipment_line_size");
        b.HasOne<Rmg.Modules.Shipment.Domain.Shipment>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ShipmentId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id });
    }
}
