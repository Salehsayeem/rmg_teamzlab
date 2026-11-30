using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.Costing.Domain;

namespace Rmg.Modules.Costing.Infrastructure;

// costing_sheet header — mirrors BomConfiguration's discipline. The cross-module FK to
// pdm.style_version is raw SQL in the hand-written 003_CostingFks migration (ruling W2-b: no EF
// navigation across modules), so only the tenant-scoped unique (tenant_id, code) and the
// (tenant_id, id) alternate key (FK target of costing_line) are declared here.
public sealed class CostSheetConfiguration : TenantEntityConfiguration<CostSheet>
{
    public override void Configure(EntityTypeBuilder<CostSheet> b)
    {
        base.Configure(b);
        b.ToTable("costing_sheet", tb =>
        {
            tb.HasCheckConstraint("ck_costing_sheet_status", "status IN ('Draft', 'Submitted', 'Approved')");
            tb.HasCheckConstraint(
                "ck_costing_sheet_money",
                "quoted_price >= 0 AND overhead_pct >= 0 AND overhead_pct <= 100 AND commission_pct >= 0 AND commission_pct <= 100");
        });
        b.Property(x => x.Code).HasColumnName("code");
        b.Property(x => x.StyleVersionId).HasColumnName("style_version_id");
        b.Property(x => x.Currency).HasColumnName("currency");
        b.Property(x => x.QuotedPrice).HasColumnName("quoted_price").HasColumnType("numeric(18,2)");
        b.Property(x => x.OverheadPct).HasColumnName("overhead_pct").HasColumnType("numeric(5,2)").HasDefaultValue(0m);
        b.Property(x => x.CommissionPct).HasColumnName("commission_pct").HasColumnType("numeric(5,2)").HasDefaultValue(0m);
        b.Property(x => x.Status).HasColumnName("status");
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
    }
}

// costing_line — one cost head of a sheet. Only the same-module composite FK (sheet) is EF-declared;
// material and UOM references are raw-SQL FKs in 003_CostingFks and validated in the service.
public sealed class CostSheetLineConfiguration : TenantEntityConfiguration<CostSheetLine>
{
    public override void Configure(EntityTypeBuilder<CostSheetLine> b)
    {
        base.Configure(b);
        b.ToTable("costing_line", tb =>
        {
            tb.HasCheckConstraint("ck_costing_line_head", "cost_head IN ('Material', 'Labor', 'Other')");
            tb.HasCheckConstraint("ck_costing_line_qty", "qty IS NULL OR qty > 0");
            tb.HasCheckConstraint("ck_costing_line_sam", "sam_minutes IS NULL OR sam_minutes > 0");
            tb.HasCheckConstraint("ck_costing_line_rate", "rate >= 0");
            tb.HasCheckConstraint("ck_costing_line_amount", "amount >= 0");
        });
        b.Property(x => x.CostSheetId).HasColumnName("costing_sheet_id");
        b.Property(x => x.LineNo).HasColumnName("line_no");
        b.Property(x => x.CostHead).HasColumnName("cost_head");
        b.Property(x => x.MaterialId).HasColumnName("material_id");
        b.Property(x => x.Description).HasColumnName("description");
        b.Property(x => x.SamMinutes).HasColumnName("sam_minutes").HasColumnType("numeric(18,4)");
        b.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        b.Property(x => x.UomCode).HasColumnName("uom_code");
        b.Property(x => x.Rate).HasColumnName("rate").HasColumnType("numeric(18,4)");
        // 18,4 not money-18,2 (ruling 2026-11-30): a line amount is consumption × rate — the demo
        // vector's 1.512 etc. carry 3-4 decimals, and R-CST-5 pins no-rounding. Fix-forward migration
        // Alters the applied 18,2 column (never edited in place).
        b.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,4)");
        b.HasOne<CostSheet>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CostSheetId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id });
    }
}
