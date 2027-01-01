using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.Costing.Domain;
using Rmg.Modules.Sampling.Domain;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Merchandising.Domain;
using Rmg.Modules.Organization.Domain;
using Rmg.Modules.ProductEngineering.Domain;
using Rmg.Modules.Production.Domain;

namespace Rmg.Database;

/// <summary>Tenant-scoped view over RmgDbContext: carries the TenantEntity global query filter, which must
/// root on a context instance to re-evaluate per request — EF constantizes query filters, so a plain
/// static/ambient read is baked into the cached query plan at first execution (the documented workaround
/// for filters outside OnModelCreating, "dummy context", adapted: configurations cannot reference
/// RmgDbContext without closing a project cycle, so the context-rooted filter lives here). Non-tenant
/// reads (login, seeding) continue on the base RmgDbContext.</summary>
public class TenantScopedDbContext(DbContextOptions<RmgDbContext> options) : RmgDbContext(options)
{
    /// <summary>The ambient request tenant, mirrored from ITenantContext per request (Program.cs guard
    /// block); read by the filter below once per query execution.</summary>
    public Guid? AmbientTenantId => TenantEntity.AmbientTenantId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Replaces TenantEntityConfiguration's fail-closed null filter (the last HasQueryFilter call wins).
        modelBuilder.Entity<Facility>().HasQueryFilter(f => f.TenantId == AmbientTenantId);

        // Task 9 (T4 carry-over): AppUser is tenant-pinned on this context only. Its configuration
        // deliberately carries NO fail-closed filter because login (AuthUserStore), the seeder and the
        // test harness query users on the base RmgDbContext — before any tenant is known — and must
        // keep seeing them. Controller-side user reads run here, where the filter closes the leak.
        modelBuilder.Entity<AppUser>().HasQueryFilter(u => u.TenantId == AmbientTenantId);

        // Task 11 (PDM): material is tenant-pinned on this context, same as Facility above.
        modelBuilder.Entity<Material>().HasQueryFilter(m => m.TenantId == AmbientTenantId);

        // BEGIN Task 12+13 (PDM): style/version/variant/bom/bom_line tenant-pinned on this context,
        // same as Facility/AppUser/Material above — additive block only.
        modelBuilder.Entity<Style>().HasQueryFilter(s => s.TenantId == AmbientTenantId);
        modelBuilder.Entity<StyleVersion>().HasQueryFilter(v => v.TenantId == AmbientTenantId);
        modelBuilder.Entity<StyleVariant>().HasQueryFilter(v => v.TenantId == AmbientTenantId);
        modelBuilder.Entity<Bom>().HasQueryFilter(b => b.TenantId == AmbientTenantId);
        modelBuilder.Entity<BomLine>().HasQueryFilter(l => l.TenantId == AmbientTenantId);
        // END Task 12+13 (PDM)

        // BEGIN Task 14 (ORD): customer order + lines + sizes + schedules tenant-pinned on this
        // context, same additive pattern as above.
        modelBuilder.Entity<CustomerOrder>().HasQueryFilter(o => o.TenantId == AmbientTenantId);
        modelBuilder.Entity<OrderLine>().HasQueryFilter(l => l.TenantId == AmbientTenantId);
        modelBuilder.Entity<SizeQuantity>().HasQueryFilter(s => s.TenantId == AmbientTenantId);
        modelBuilder.Entity<DeliverySchedule>().HasQueryFilter(d => d.TenantId == AmbientTenantId);
        // END Task 14 (ORD)

        // BEGIN Costing pilot slice (2026-11-30): costing_sheet + costing_line tenant-pinned on
        // this context, same additive pattern as above — without these the base configuration's
        // fail-closed filter (_ => false) makes every costing read match no rows.
        modelBuilder.Entity<CostSheet>().HasQueryFilter(s => s.TenantId == AmbientTenantId);
        modelBuilder.Entity<CostSheetLine>().HasQueryFilter(l => l.TenantId == AmbientTenantId);
        // END

        // BEGIN Sampling pilot slice (2026-11-30): sampling_round tenant-pinned on this context,
        // same additive pattern — without it the fail-closed filter makes every read match no rows.
        modelBuilder.Entity<SamplingRound>().HasQueryFilter(r => r.TenantId == AmbientTenantId);
        // END

        // BEGIN Production pilot slice (2026-11-30): production_order tenant-pinned on this
        // context, same additive pattern — without it the fail-closed filter makes every read
        // match no rows (costing/sampling lesson).
        modelBuilder.Entity<ProductionOrder>().HasQueryFilter(o => o.TenantId == AmbientTenantId);
        // END

        // BEGIN Production BOM snapshot (2026-12-31, R-ENG-1): production_bom_snapshot tenant-pinned on
        // this context, same additive pattern — without it the fail-closed filter matches no rows.
        modelBuilder.Entity<ProductionBomSnapshot>().HasQueryFilter(s => s.TenantId == AmbientTenantId);
        // END

        // BEGIN Shipment pilot slice (2026-12-01): shipment tenant-pinned on this context, same
        // additive pattern — without it the fail-closed filter makes every read match no rows
        // (costing/sampling lesson).
        modelBuilder.Entity<Rmg.Modules.Shipment.Domain.Shipment>().HasQueryFilter(s => s.TenantId == AmbientTenantId);
        // END

        // BEGIN Shipment pack lists (2026-12-31): shipment_line tenant-pinned on this context,
        // same additive pattern — without it the fail-closed filter makes every pack-list read
        // match no rows.
        modelBuilder.Entity<Rmg.Modules.Shipment.Domain.ShipmentLine>().HasQueryFilter(l => l.TenantId == AmbientTenantId);
        // END
    }
}
