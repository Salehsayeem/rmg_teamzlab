using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.Sampling.Domain;

namespace Rmg.Modules.Sampling.Infrastructure;

// sampling_round — mirrors CostingSheetConfiguration's discipline. The cross-module FK to
// pdm.style_version is raw SQL in the hand-written 004_SamplingFks migration (ruling W2-b: no EF
// navigation across modules), so only the tenant-scoped unique (tenant_id, code) and the
// (tenant_id, id) alternate key are declared here.
public sealed class SamplingRoundConfiguration : TenantEntityConfiguration<SamplingRound>
{
    public override void Configure(EntityTypeBuilder<SamplingRound> b)
    {
        base.Configure(b);
        b.ToTable("sampling_round", tb =>
        {
            tb.HasCheckConstraint("ck_sampling_round_status", "status IN ('Draft', 'Sent', 'Approved', 'Rejected')");
            tb.HasCheckConstraint("ck_sampling_round_type", "round_type IN ('Proto', 'Fit', 'SizeSet', 'PreProduction', 'Shipment')");
        });
        b.Property(x => x.Code).HasColumnName("code");
        b.Property(x => x.StyleVersionId).HasColumnName("style_version_id");
        b.Property(x => x.RoundType).HasColumnName("round_type");
        b.Property(x => x.RequestedAtUtc).HasColumnName("requested_at_utc");
        b.Property(x => x.SentAtUtc).HasColumnName("sent_at_utc");
        b.Property(x => x.DecisionAtUtc).HasColumnName("decision_at_utc");
        b.Property(x => x.Notes).HasColumnName("notes");
        b.Property(x => x.RejectReason).HasColumnName("reject_reason");
        b.Property(x => x.Status).HasColumnName("status");
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
    }
}
