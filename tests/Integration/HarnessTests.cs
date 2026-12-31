using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rmg.Database;
using Rmg.Modules.Identity.Domain;

namespace Rmg.IntegrationTests;

// Harness acceptance: bootstrap on a fresh scratch database produces every pilot table in public.
public class HarnessTests : IntegrationTestBase
{
    [Fact]
    public async Task DbMigrationsApply_AllPilotTablesInPublicSchema()
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tables = new HashSet<string>();
        await using (var cmd = new NpgsqlCommand(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public'", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                tables.Add(reader.GetString(0));
        foreach (var table in new[]
                 {
                     "tenant", "legal_entity", "facility", "tenant_locale_policy",
                     "app_user", "role", "permission", "role_permission", "user_role", "idempotency_record",
                     "outbox_message", "audit_event",
                     "buyer", "buyer_contact",
                     "customer_order", "order_line", "size_quantity", "delivery_schedule",
                     "uom", "material", "style", "style_version", "style_variant", "bom", "bom_line",
                 })
            Assert.Contains(table, tables);
    }

    // Wave 0 follow-up / wave 3 item 2 pin: reset heals pre-single-schema dev databases — the
    // legacy per-module schemas (org/iam/…) must be dropped, then the current schema re-applied.
    [Fact]
    public async Task DbReset_DropsLegacyModuleSchemas_AndRestoresCurrentSchema()
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using (var cmd = new NpgsqlCommand(
            "CREATE SCHEMA IF NOT EXISTS iam; CREATE TABLE IF NOT EXISTS iam.app_user (id uuid primary key)", conn))
            await cmd.ExecuteNonQueryAsync();

        await DbReset.ResetAsync(ConnectionString);

        await using (var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM information_schema.schemata WHERE schema_name IN ('iam','org','pdm','ord','outbox','audit')", conn))
            Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync())!);
        await using (var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'app_user'", conn))
            Assert.Equal(1L, (long)(await cmd.ExecuteScalarAsync())!);
    }

    // The anonymous verify lookup (InviteRepository.FindUserByTokenHashAsync) filters app_user by
    // token hash with no tenant predicate to narrow it — without this index every click of a
    // verify link is a sequential scan of the table.
    [Fact]
    public async Task DbMigrationsApply_IndexOnAppUserVerificationTokenHash()
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT indexdef FROM pg_indexes WHERE schemaname = 'public' AND tablename = 'app_user' " +
            "AND indexname = 'IX_app_user_verification_token_hash'", conn);

        Assert.Equal(
            "CREATE INDEX \"IX_app_user_verification_token_hash\" ON public.app_user USING btree (verification_token_hash)",
            await cmd.ExecuteScalarAsync() as string);
    }

    // M001 acceptance: bootstrap + seed produces all foundation tables and a working admin login.
    [Fact]
    public async Task M001_CreatesAllTables_AndSeedProducesAdminLogin()
    {
        await Seeder.SeedAsync(Db);

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        // All M001 tables exist in the public schema.
        var tables = new HashSet<string>();
        await using (var cmd = new NpgsqlCommand(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public'", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                tables.Add(reader.GetString(0));
        foreach (var table in new[]
                 {
                     "tenant", "legal_entity", "facility", "tenant_locale_policy",
                     "app_user", "role", "permission", "role_permission", "user_role",
                     "idempotency_record", "outbox_message", "audit_event",
                 })
            Assert.Contains(table, tables);

        // Permission catalogue fully seeded.
        await using (var cmd = new NpgsqlCommand("SELECT count(*) FROM permission", conn))
            Assert.Equal(39L, (long)(await cmd.ExecuteScalarAsync())!);

        // R-6 cross-tenant guard: user_role carries tenant_id NOT NULL and both its FKs are
        // composite, leading with tenant_id (user and role must belong to the same tenant).
        await using (var cmd = new NpgsqlCommand(
            "SELECT is_nullable FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'user_role' AND column_name = 'tenant_id'", conn))
            Assert.Equal("NO", await cmd.ExecuteScalarAsync() as string);
        await using (var cmd = new NpgsqlCommand(
            """
            SELECT count(DISTINCT tc.constraint_name) AS fk_count,
                   count(*) FILTER (WHERE kcu.ordinal_position = 1 AND kcu.column_name = 'tenant_id') AS tenant_leading
            FROM information_schema.table_constraints tc
            JOIN information_schema.key_column_usage kcu
              ON tc.constraint_name = kcu.constraint_name AND tc.constraint_schema = kcu.constraint_schema
            WHERE tc.constraint_type = 'FOREIGN KEY' AND tc.table_schema = 'public' AND tc.table_name = 'user_role'
            """, conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(2L, reader.GetInt64(0));
            Assert.Equal(2L, reader.GetInt64(1));
        }

        // Admin role has the full catalogue.
        await using (var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM role_permission rp JOIN role r ON r.id = rp.role_id WHERE r.code = 'Admin'", conn))
            Assert.Equal(39L, (long)(await cmd.ExecuteScalarAsync())!);

        // Seeded admin verifies against the default seed password.
        var admin = await Db.Set<AppUser>().SingleAsync(u => u.Email == "admin@tzl.demo");
        var hasher = new PasswordHasher<AppUser>();
        Assert.Equal(PasswordVerificationResult.Success,
            hasher.VerifyHashedPassword(admin, admin.PasswordHash!, "Admin#12345"));
    }
}
