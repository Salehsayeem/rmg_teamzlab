using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Rmg.Modules.Costing.Domain;
using Rmg.Modules.Identity.Application;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Sampling.Domain;
using Rmg.Modules.Merchandising.Domain;
using Rmg.Modules.Organization.Domain;
using Rmg.Modules.ProductEngineering.Domain;
using Rmg.Modules.Production.Application;
using Rmg.Modules.Production.Domain;
using Rmg.Modules.Shipment.Domain;

namespace Rmg.Database;

// Pilot seed: demo tenant + org structure, IAM catalogue, roles, and the demo logins (admin plus one
// user per role). Two blocks, each idempotent: tenant/org/catalogue/roles are created once and skipped
// on every later run; users + role grants are ensured (lookup before insert) so demo logins also land
// on dev databases seeded before they existed. Used by the db-reset CLI and the Api Development boot hook.
public static class Seeder
{
    public const string DefaultAdminPassword = "Admin#12345";

    private const string TenantCode = "TZL";

    // Spec §5 catalogue — module.resource.action. Public: the seed-grant tests assert Admin's exact set
    // against it. Values live in Identity.Application so runtime provisioning shares one source.
    public static IReadOnlyList<(string Code, string Description)> Permissions { get; } = PermissionCatalogue.Entries;
    public static async Task SeedAsync(RmgDbContext db, string adminPassword = DefaultAdminPassword)
    {
        var now = DateTime.UtcNow;
        var by = "seed";

        if (!await db.Set<Tenant>().AnyAsync(t => t.Code == TenantCode))
        {
            var tenant = new Tenant
            {
                Id = Guid.NewGuid(),
                Name = "TeamzLab Demo Ltd.",
                Code = TenantCode,
                DefaultLocale = "en",
                RequireMakerChecker = false,
                Revision = 1,
                CreatedAtUtc = now,
                CreatedBy = by,
            };
            db.Add(tenant);
            db.AddRange(
                new TenantLocalePolicy { Id = Guid.NewGuid(), TenantId = tenant.Id, Locale = "en", IsDefault = true, Revision = 1, CreatedAtUtc = now, CreatedBy = by },
                new TenantLocalePolicy { Id = Guid.NewGuid(), TenantId = tenant.Id, Locale = "bn", IsDefault = false, Revision = 1, CreatedAtUtc = now, CreatedBy = by });

            var legalEntity = new LegalEntity
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                Code = "TZL-HQ",
                Name = "TeamzLab Demo Ltd.",
                Country = "BD",
                Revision = 1,
                CreatedAtUtc = now,
                CreatedBy = by,
            };
            db.Add(legalEntity);
            db.Add(new Facility
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                LegalEntityId = legalEntity.Id,
                Code = "FAC-01",
                Name = "TeamzLab Demo Facility",
                Timezone = "Asia/Dhaka",
                Address = null,
                Revision = 1,
                CreatedAtUtc = now,
                CreatedBy = by,
            });

            db.AddRange(Permissions.Select(p => new Permission { Code = p.Code, Description = p.Description }));

            var roles = PermissionCatalogue.GrantSets.Keys.ToArray()
                .Select(code => new Role { Id = Guid.NewGuid(), TenantId = tenant.Id, Code = code, Revision = 1, CreatedAtUtc = now, CreatedBy = by })
                .ToList();
            db.AddRange(roles);
            await db.SaveChangesAsync();
        }

        // Users + role grants: ensure-by-lookup regardless of tenant age, so the demo logins reach
        // databases seeded before they existed. Additive only — never removes existing rows.
        var tenantId = await db.Set<Tenant>().Where(t => t.Code == TenantCode).Select(t => t.Id).SingleAsync();

        // Additive catalogue (old-guard upgrade path): permission rows for codes introduced after a
        // database was first seeded — the grant ensure below needs their rows to exist. Additive only.
        var existingPermCodes = await db.Set<Permission>().Select(p => p.Code).ToListAsync();
        db.AddRange(Permissions
            .Where(p => !existingPermCodes.Contains(p.Code))
            .Select(p => new Permission { Code = p.Code, Description = p.Description }));

        var roleIds = await db.Set<Role>().Where(r => r.TenantId == tenantId)
            .ToDictionaryAsync(r => r.Code, r => r.Id);

        var hasher = new PasswordHasher<AppUser>();
        foreach (var (email, displayName, roleCode) in new[]
                 {
                     ("admin@tzl.demo", "Admin", "Admin"),
                     ("merchandiser@tzl.demo", "Merchandiser", "Merchandiser"),
                     ("approver@tzl.demo", "Approver", "Approver"),
                 })
        {
            if (await db.Set<AppUser>().AnyAsync(u => u.Email == email))
                continue;
            var user = new AppUser
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Email = email,
                DisplayName = displayName,
                IsActive = true,
                Revision = 1,
                CreatedAtUtc = now,
                CreatedBy = by,
            };
            user.PasswordHash = hasher.HashPassword(user, adminPassword);
            db.AddRange(user, new UserRole { TenantId = tenantId, UserId = user.Id, RoleId = roleIds[roleCode] });
        }

        var grants = PermissionCatalogue.GrantSets;
        foreach (var (roleCode, codes) in grants)
        {
            var roleId = roleIds[roleCode];
            var existing = await db.Set<RolePermission>().Where(rp => rp.RoleId == roleId)
                .Select(rp => rp.PermissionCode).ToListAsync();
            db.AddRange(codes.Except(existing).Select(c => new RolePermission { RoleId = roleId, PermissionCode = c }));
        }

        await db.SaveChangesAsync();
    }

    // Spec §8 (FND-028) demo dataset, layered on SeedAsync's tenant/iam rows: buyer BUY-001 with a
    // contact, the fabric/thread/button material set, style STY-001 Approved with a 3 colors × 4
    // sizes variant matrix, its released BOM, and order ORD-001 Confirmed. No extra dataset users
    // (SeedAsync owns the demo logins — same password source) and no outbox/audit
    // rows (seed data, not commands). Idempotent — no-op when ORD-001 exists in the demo tenant.
    // Runs on the base context, whose fail-closed tenant filter hides everything: reads use
    // IgnoreQueryFilters(). Demo tenant resolved defensively (first by Id, skip when none) so a
    // multi-tenant dev DB cannot crash the boot.
    public static async Task DemoSeedAsync(RmgDbContext db)
    {
        if (await DemoTenantIdAsync(db) is not { } tenantId)
            return;
        if (await db.Set<CustomerOrder>().IgnoreQueryFilters().AnyAsync(o => o.TenantId == tenantId && o.Code == "ORD-001"))
            return;

        var now = DateTime.UtcNow;
        var by = "seed";

        // Buyer BUY-001 + contact (spec §8: 1 buyer with contact).
        var buyer = new Buyer
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "BUY-001",
            Name = "Acme Apparel Ltd.",
            Country = "BD",
            Currency = "USD",
            Status = "Active",
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        };
        var contact = new BuyerContact
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BuyerId = buyer.Id,
            Name = "Nadia Islam",
            Email = "nadia@acme.demo",
            Phone = "+8801700000000",
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        };

        // Material set: fabric + thread + button (uom codes from the 003_PdmMaster catalogue).
        var fabric = new Material
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "RM-FAB-01",
            Name = "Cotton single jersey 180 gsm",
            Category = "Fabric",
            BaseUomCode = "KG",
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        };
        var thread = new Material
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "RM-THR-01",
            Name = "Polyester spun thread 120",
            Category = "Trims",
            BaseUomCode = "KG",
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        };
        var button = new Material
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "RM-BTN-01",
            Name = "2-hole button 15 mm",
            Category = "Trims",
            BaseUomCode = "PC",
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        };

        // Style STY-001 Approved, version 1, 3 colors × 4 sizes variant matrix.
        var style = new Style
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "STY-001",
            Name = "Classic Polo Tee",
            Season = "SS26",
            Category = "Polo",
            BuyerId = buyer.Id,
            Status = "Approved",
            Revision = 2,
            CreatedAtUtc = now,
            CreatedBy = by,
            UpdatedAtUtc = now,
            UpdatedBy = by,
        };
        var version = new StyleVersion
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            StyleId = style.Id,
            Version = 1,
            Status = "Approved",
            ApprovedAtUtc = now,
            Revision = 2,
            CreatedAtUtc = now,
            CreatedBy = by,
            UpdatedAtUtc = now,
            UpdatedBy = by,
        };
        string[] colors = ["NAVY", "WHITE", "BLACK"];
        string[] sizes = ["S", "M", "L", "XL"];
        var variants = colors.SelectMany(c => sizes.Select(s => new StyleVariant
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            StyleVersionId = version.Id,
            ColorCode = c,
            SizeCode = s,
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        })).ToArray();

        // Released BOM (3 lines) pinned to the Approved version.
        var bom = new Bom
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            StyleVersionId = version.Id,
            Status = "Released",
            Revision = 2,
            CreatedAtUtc = now,
            CreatedBy = by,
            UpdatedAtUtc = now,
            UpdatedBy = by,
        };
        var bomLines = new[]
        {
            (fabric.Id, 0.32m, "KG", 5m), (thread.Id, 0.02m, "KG", 5m), (button.Id, 12m, "PC", 0m),
        }.Select(x => new BomLine
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BomId = bom.Id,
            MaterialId = x.Item1,
            QtyPerUnit = x.Item2,
            UomCode = x.Item3,
            WastePct = x.Item4,
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        }).ToArray();

        // Order ORD-001 Confirmed — one line over the whole matrix, line_qty = Σ sizes = 14400.
        var order = new CustomerOrder
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "ORD-001",
            BuyerId = buyer.Id,
            BuyerPo = "PO-2026-0001",
            Currency = "USD",
            OrderDate = new DateOnly(2026, 1, 15),
            Status = "Confirmed",
            Revision = 2,
            CreatedAtUtc = now,
            CreatedBy = by,
            UpdatedAtUtc = now,
            UpdatedBy = by,
        };
        var orderLine = new OrderLine
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            OrderId = order.Id,
            LineNo = 1,
            StyleId = style.Id,
            StyleVersionId = version.Id,
            Price = 4.25m,
            LineQty = 14400m, // 12 cells × 1200
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        };
        var orderSizes = colors.SelectMany(c => sizes.Select(s => new SizeQuantity
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            OrderLineId = orderLine.Id,
            ColorCode = c,
            SizeCode = s,
            Qty = 1200m,
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        })).ToArray();
        var schedules = new[]
        {
            (new DateOnly(2026, 3, 15), 8640m),
            (new DateOnly(2026, 4, 15), 5760m),
        }.Select(x => new DeliverySchedule
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            OrderLineId = orderLine.Id,
            ShipDate = x.Item1,
            Qty = x.Item2,
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        }).ToArray();

        // Two-phase save: the cross-module FKs (ord.order_line → pdm.*, ord.customer_order →
        // ord.buyer) are raw SQL, invisible to EF's topological insert sort — so the pdm/ord
        // parents must be committed before the order rows. Seed data, so two transactions are fine.
        db.AddRange(buyer, contact, fabric, thread, button, style, version, bom);
        db.AddRange(variants);
        db.AddRange(bomLines);
        await db.SaveChangesAsync();

        db.AddRange(order, orderLine);
        db.AddRange(orderSizes);
        db.AddRange(schedules);
        await db.SaveChangesAsync();
    }

    // Costing demo (plan ruling R-CST-7, 2026-11-30): one Submitted sheet CST-001 against STY-001
    // v1's released BOM — material lines mirroring the BOM consumptions with quote rates, a labor
    // SAM line and an Other line, 8% overhead / 5% commission / 6.50 quoted (the R-CST-5 demo
    // vector: direct 4.435, total 5.01155). Own guard + parents looked up by code, so it also
    // back-fills dev databases demo-seeded before costing existed (soft-skips when the demo style
    // or its released BOM is missing — a boot-time call must never crash on an old database).
    // Demo seeds pin ONE tenant: a dev DB holding several must not crash the boot — first tenant
    // by Id (deterministic), none → the caller skips the seed. The per-module guard/lookups scope
    // to that tenant (see the DemoXSeedAsync methods).
    private static async Task<Guid?> DemoTenantIdAsync(RmgDbContext db) =>
        await db.Set<Tenant>().OrderBy(t => t.Id).Select(t => (Guid?)t.Id).FirstOrDefaultAsync();

    // Submitted, not Approved: a queue example that never self-approves. Seed data — no outbox/audit
    // rows, like DemoSeedAsync.
    public static async Task DemoCostingSeedAsync(RmgDbContext db)
    {
        if (await DemoTenantIdAsync(db) is not { } tenantId)
            return;
        if (await db.Set<CostSheet>().IgnoreQueryFilters().AnyAsync(s => s.TenantId == tenantId && s.Code == "CST-001"))
            return;
        var versionId = await db.Set<StyleVersion>().IgnoreQueryFilters()
            .Join(db.Set<Style>().IgnoreQueryFilters(), v => v.StyleId, st => st.Id, (v, st) => new { v, st })
            .Where(x => x.v.TenantId == tenantId && x.st.Code == "STY-001" && x.v.Version == 1)
            .Select(x => (Guid?)x.v.Id)
            .SingleOrDefaultAsync();
        if (versionId is null)
            return;

        var bomRows = await db.Set<BomLine>().IgnoreQueryFilters()
            .Join(db.Set<Bom>().IgnoreQueryFilters(),
                l => new { l.TenantId, BomId = l.BomId }, b => new { b.TenantId, BomId = b.Id },
                (l, b) => new { l, b })
            .Where(x => x.b.TenantId == tenantId && x.b.StyleVersionId == versionId && x.b.Status == "Released")
            .Join(db.Set<Material>().IgnoreQueryFilters(),
                x => new { x.l.TenantId, MaterialId = x.l.MaterialId }, m => new { m.TenantId, MaterialId = m.Id },
                (x, m) => new { x.l, MaterialCode = m.Code })
            .OrderBy(x => x.MaterialCode)
            .ToListAsync();
        if (bomRows.Count == 0)
            return;

        // Quote rates per demo material (unknown codes default to 1.00 — the analyst's placeholder).
        var rates = new Dictionary<string, decimal>
        {
            ["RM-FAB-01"] = 4.50m, ["RM-THR-01"] = 3.00m, ["RM-BTN-01"] = 0.05m,
        };

        var now = DateTime.UtcNow;
        var by = "seed";
        var sheet = new CostSheet
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "CST-001",
            StyleVersionId = versionId.Value,
            Currency = "USD",
            QuotedPrice = 6.50m,
            OverheadPct = 8m,
            CommissionPct = 5m,
            Status = "Submitted",
            Revision = 2, // staged at 1, submitted by the seed itself
            CreatedAtUtc = now,
            CreatedBy = by,
            UpdatedAtUtc = now,
            UpdatedBy = by,
        };
        var lines = bomRows.Select((x, i) =>
        {
            var qty = x.l.QtyPerUnit * (1 + x.l.WastePct / 100m); // consumption incl. waste, 4-dp exact in decimal
            var rate = rates.GetValueOrDefault(x.MaterialCode, 1.00m);
            return new CostSheetLine
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                CostSheetId = sheet.Id,
                LineNo = i + 1,
                CostHead = "Material",
                MaterialId = x.l.MaterialId,
                Description = null,
                SamMinutes = null,
                Qty = qty,
                UomCode = x.l.UomCode,
                Rate = rate,
                Amount = qty * rate, // derived at the write, R-CST-5
                Revision = 1,
                CreatedAtUtc = now,
                CreatedBy = by,
            };
        }).ToList();
        lines.Add(new CostSheetLine
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CostSheetId = sheet.Id,
            LineNo = lines.Count + 1,
            CostHead = "Labor",
            Description = "Cutting & sewing SAM",
            SamMinutes = 18m,
            Rate = 0.12m, // per minute
            Amount = 2.16m,
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        });
        lines.Add(new CostSheetLine
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CostSheetId = sheet.Id,
            LineNo = lines.Count + 2,
            CostHead = "Other",
            Description = "Poly bag + carton",
            Qty = 1m,
            Rate = 0.10m,
            Amount = 0.10m,
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        });

        // Parents (style_version) committed long ago; the sheet→version FK is raw SQL but already
        // satisfied — one save is safe (lines' sheet FK is EF-declared and sorted).
        db.Add(sheet);
        db.AddRange(lines);
        await db.SaveChangesAsync();
    }

    // Sampling demo (plan ruling R-SMP-6, 2026-11-30): one Sent Fit round SMP-001 against STY-001
    // v1 — the queue example (dispatched to the buyer, awaiting decision; never self-decides). Own
    // guard + parents looked up by code + soft skips, so a boot-time call never crashes on an old
    // database. Seed data — no outbox/audit rows, like DemoSeedAsync.
    public static async Task DemoSamplingSeedAsync(RmgDbContext db)
    {
        if (await DemoTenantIdAsync(db) is not { } tenantId)
            return;
        if (await db.Set<SamplingRound>().IgnoreQueryFilters().AnyAsync(r => r.TenantId == tenantId && r.Code == "SMP-001"))
            return;
        var versionId = await db.Set<StyleVersion>().IgnoreQueryFilters()
            .Join(db.Set<Style>().IgnoreQueryFilters(), v => v.StyleId, st => st.Id, (v, st) => new { v, st })
            .Where(x => x.v.TenantId == tenantId && x.st.Code == "STY-001" && x.v.Version == 1)
            .Select(x => (Guid?)x.v.Id)
            .SingleOrDefaultAsync();
        if (versionId is null)
            return;

        var now = DateTime.UtcNow;
        var by = "seed";
        db.Add(new SamplingRound
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "SMP-001",
            StyleVersionId = versionId.Value,
            RoundType = "Fit",
            RequestedAtUtc = now,
            SentAtUtc = now,
            Notes = "Fit sample dispatched to the buyer",
            Status = "Sent",
            Revision = 2, // staged at 1, sent by the seed itself
            CreatedAtUtc = now,
            CreatedBy = by,
            UpdatedAtUtc = now,
            UpdatedBy = by,
        });
        await db.SaveChangesAsync();
    }

    // Production demo (plan ruling R-ENG-6, 2026-11-30): one Released order PRO-001 against STY-001
    // v1 (optionally pinned to demo facility FAC-01) — the frozen engineering reference example; the
    // release was the seed's own act, never a queued decision. Since the BOM snapshot landed
    // (R-ENG-1, 2026-12-31) the order carries its material list: the version's released BOM, captured
    // the way a release captures it. A database demo-seeded before that holds PRO-001 without rows —
    // the seed back-fills them and leaves the order itself alone. Own guard + parents looked up by
    // code + soft skips, so a boot-time call never crashes on an old database: where the snapshot
    // table does not exist yet (its migration not applied) or the demo version has no released BOM,
    // PRO-001 is seeded without a material list. Seed data — no outbox/audit rows, like DemoSeedAsync.
    public static async Task DemoProductionSeedAsync(RmgDbContext db)
    {
        if (await DemoTenantIdAsync(db) is not { } tenantId)
            return;
        var existing = await db.Set<ProductionOrder>().IgnoreQueryFilters()
            .SingleOrDefaultAsync(o => o.TenantId == tenantId && o.Code == "PRO-001");
        var snapshotReady = (await db.Database.GetAppliedMigrationsAsync()).Contains(BomSnapshotMigration);
        if (existing is not null && (!snapshotReady || await db.Set<ProductionBomSnapshot>().IgnoreQueryFilters()
                .AnyAsync(s => s.TenantId == tenantId && s.ProductionOrderId == existing.Id)))
            return; // seeded already, material list included wherever the table exists
        var versionId = await db.Set<StyleVersion>().IgnoreQueryFilters()
            .Join(db.Set<Style>().IgnoreQueryFilters(), v => v.StyleId, st => st.Id, (v, st) => new { v, st })
            .Where(x => x.v.TenantId == tenantId && x.st.Code == "STY-001" && x.v.Version == 1)
            .Select(x => (Guid?)x.v.Id)
            .SingleOrDefaultAsync();
        if (versionId is null)
            return;
        var facilityId = await db.Set<Facility>().IgnoreQueryFilters()
            .Where(f => f.TenantId == tenantId && f.Code == "FAC-01")
            .Select(f => (Guid?)f.Id)
            .SingleOrDefaultAsync();
        // The demo version's released BOM (one per version) and its lines, in the capture's own order
        // (ProductionRepository.ReleasedBomLinesAsync) — what PRO-001's release would have captured.
        var bomId = snapshotReady
            ? await db.Set<Bom>().IgnoreQueryFilters()
                .Where(b => b.TenantId == tenantId && b.StyleVersionId == versionId.Value && b.Status == "Released")
                .Select(b => (Guid?)b.Id)
                .SingleOrDefaultAsync()
            : null;
        List<BomLine> bomLines = bomId is null
            ? []
            : await db.Set<BomLine>().IgnoreQueryFilters()
                .Where(l => l.TenantId == tenantId && l.BomId == bomId.Value)
                .OrderBy(l => l.CreatedAtUtc).ThenBy(l => l.Id)
                .ToListAsync();

        var now = DateTime.UtcNow;
        var by = "seed";
        // A back-fill leaves the order alone; a fresh database gets order and list in one save (the
        // snapshot → order FK is EF-declared, so the insert order is sorted).
        var order = existing ?? new ProductionOrder
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "PRO-001",
            StyleVersionId = versionId.Value,
            FacilityId = facilityId,
            PlannedQty = 14400m, // the ORD-001 line quantity — the whole matrix cut in one order
            OrderDate = new DateOnly(2026, 1, 20),
            DueDate = new DateOnly(2026, 4, 10),
            Status = "Released",
            ReleasedAtUtc = now,
            Revision = 2, // staged at 1, released by the seed itself
            CreatedAtUtc = now,
            CreatedBy = by,
            UpdatedAtUtc = now,
            UpdatedBy = by,
        };
        if (existing is null)
            db.Add(order);
        db.AddRange(bomLines.Select((line, i) => new ProductionBomSnapshot
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProductionOrderId = order.Id,
            LineNo = i + 1,
            SourceBomId = line.BomId,
            MaterialId = line.MaterialId,
            QtyPerUnit = line.QtyPerUnit,
            UomCode = line.UomCode,
            WastePct = line.WastePct,
            RequiredQty = ProductionBomMath.RequiredQty(line.QtyPerUnit, order.PlannedQty, line.WastePct),
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = by,
        }));
        await db.SaveChangesAsync();
    }

    // The migration that creates production_bom_snapshot — read off the migration itself, so the
    // seed's gate cannot drift from the id dotnet ef stamps on it.
    // The migration that creates production_bom_snapshot — read off the migration itself, so the
    // seed's gate cannot drift from the id dotnet ef stamps on it.
    private static readonly string BomSnapshotMigration =
        typeof(Migrations.ProductionBomSnapshot).GetCustomAttribute<MigrationAttribute>()!.Id;

    // Shipment demo (plan ruling R-SHP-6, 2026-12-01): one Dispatched consignment SHP-001 against
    // ORD-001 (optionally pinned to demo facility FAC-01) — the handed-to-carrier queue example;
    // the dispatch was the seed's own act, never a queued decision, and delivery stays open (a
    // queue example that never self-completes). Own guard + parent looked up by code + soft skips,
    // so a boot-time call never crashes on an old database. Seed data — no outbox/audit rows, like
    // DemoSeedAsync.
    public static async Task DemoShipmentSeedAsync(RmgDbContext db)
    {
        if (await DemoTenantIdAsync(db) is not { } tenantId)
            return;
        if (await db.Set<Shipment>().IgnoreQueryFilters().AnyAsync(s => s.TenantId == tenantId && s.Code == "SHP-001"))
            return;
        var orderId = await db.Set<CustomerOrder>().IgnoreQueryFilters()
            .Where(o => o.TenantId == tenantId && o.Code == "ORD-001")
            .Select(o => (Guid?)o.Id)
            .SingleOrDefaultAsync();
        if (orderId is null)
            return;
        var facilityId = await db.Set<Facility>().IgnoreQueryFilters()
            .Where(f => f.TenantId == tenantId && f.Code == "FAC-01")
            .Select(f => (Guid?)f.Id)
            .SingleOrDefaultAsync();

        var now = DateTime.UtcNow;
        var by = "seed";
        db.Add(new Shipment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "SHP-001",
            CustomerOrderId = orderId.Value,
            FacilityId = facilityId,
            Cartons = 120,
            ShipmentDate = DateOnly.FromDateTime(now),
            Carrier = "Demo Air Cargo",
            ConsignmentNo = "CN-2026-0001",
            Status = "Dispatched",
            DispatchedAtUtc = now,
            Revision = 2, // staged at 1, dispatched by the seed itself
            CreatedAtUtc = now,
            CreatedBy = by,
            UpdatedAtUtc = now,
            UpdatedBy = by,
        });
        await db.SaveChangesAsync();
    }

    // Pack list on the demo consignment (plan ruling R-SHP-1, 2026-12-31): SHP-001 accounts for
    // its 120 cartons across ORD-001's color × size grid — the cartons split evenly over the
    // ordered cells, and each carton carries as many units as the cell has ordered (1200 ordered
    // in 10 cartons = 120 per carton), so the consignment is exactly the order and never past it.
    // Own guard + parents looked up by code + soft skips, so a boot-time call never crashes on an
    // old database; a SHP-001 that predates the pack list is back-filled (it is Dispatched, so no
    // one could have authored a list on it). Seed data — no outbox/audit rows, like its
    // neighbours. Callers gate it on the shipment_line migration being applied (the Api boot hook).
    public static async Task DemoShipmentPackListSeedAsync(RmgDbContext db)
    {
        if (await DemoTenantIdAsync(db) is not { } tenantId)
            return;
        var shipment = await db.Set<Shipment>().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId && s.Code == "SHP-001")
            .Select(s => new { s.Id, s.CustomerOrderId, s.Cartons })
            .SingleOrDefaultAsync();
        if (shipment is null)
            return;
        if (await db.Set<ShipmentLine>().IgnoreQueryFilters().AnyAsync(l => l.TenantId == tenantId && l.ShipmentId == shipment.Id))
            return;

        // The grid of the order SHP-001 is pinned to, in line → color → size order.
        var cells = await (
                from line in db.Set<OrderLine>().IgnoreQueryFilters()
                join cell in db.Set<SizeQuantity>().IgnoreQueryFilters()
                    on new { line.TenantId, OrderLineId = line.Id } equals new { cell.TenantId, cell.OrderLineId }
                where line.TenantId == tenantId && line.OrderId == shipment.CustomerOrderId
                orderby line.LineNo, cell.ColorCode, cell.SizeCode
                select cell)
            .ToListAsync();
        var cartonsPerCell = cells.Count == 0 ? 0 : shipment.Cartons / cells.Count;
        if (cartonsPerCell < 1)
            return; // no cells to pack, or fewer cartons than cells

        var now = DateTime.UtcNow;
        var by = "seed";
        var remainder = shipment.Cartons % cells.Count; // a count that does not divide evenly: the leading cells take one more
        db.AddRange(cells.Select((cell, i) =>
        {
            var cartons = cartonsPerCell + (i < remainder ? 1 : 0);
            var unitsPerCarton = Math.Max(1, (int)Math.Floor(cell.Qty / cartons)); // floored, so a cell is never over-packed
            return new ShipmentLine
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ShipmentId = shipment.Id,
                LineNo = i + 1,
                OrderLineId = cell.OrderLineId,
                ColorCode = cell.ColorCode,
                SizeCode = cell.SizeCode,
                Cartons = cartons,
                UnitsPerCarton = unitsPerCarton,
                Qty = (decimal)cartons * unitsPerCarton, // derived at the write, never client-set
                Revision = 1,
                CreatedAtUtc = now,
                CreatedBy = by,
            };
        }));
        await db.SaveChangesAsync();
    }
}
