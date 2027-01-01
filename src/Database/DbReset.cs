using Microsoft.EntityFrameworkCore;

namespace Rmg.Database;

// Full local reset: drop the pilot tables (all in the public schema) + migration history, re-apply
// migrations (forward-only) from scratch, so `reset` always yields exactly the current schema.
public static class DbReset
{
    // Identifiers come from this internal whitelist, never user input.
    internal static readonly string[] PilotTables =
    [
        "tenant", "legal_entity", "facility", "tenant_locale_policy",
        "app_user", "invite", "role", "permission", "role_permission", "user_role", "idempotency_record",
        "outbox_message", "audit_event",
        "buyer", "buyer_contact",
        "customer_order", "order_line", "size_quantity", "delivery_schedule",
        "uom", "material", "style", "style_version", "style_variant", "bom", "bom_line",
        "costing_sheet", "costing_line",
        "sampling_round",
        "production_bom_snapshot",
        "production_order",
        "shipment_line", // pack list child of shipment (the drops are CASCADE, so order is not load-bearing)
        "shipment",
    ];

    public static async Task ResetAsync(string connectionString)
    {
        await using var db = new RmgDbContext(new DbContextOptionsBuilder<RmgDbContext>()
            .UseNpgsql(connectionString)
            .Options);

        // The history table is quoted: it is mixed-case, so the unquoted form folds to lowercase
        // and silently matches nothing. The legacy module schema names below are inline literals
        // (not the PilotTables whitelist); they drop so pre-single-schema dev databases are cleaned too.
        var sql = string.Join("; ", PilotTables.Select(t => $"DROP TABLE IF EXISTS public.{t} CASCADE"))
            + "; DROP SCHEMA IF EXISTS iam, org, pdm, ord, outbox, audit CASCADE"
            + "; DROP TABLE IF EXISTS public.\"__EFMigrationsHistory\"";
        await db.Database.ExecuteSqlRawAsync(sql);

        await DbBootstrapper.MigrateAsync(connectionString);
    }
}
