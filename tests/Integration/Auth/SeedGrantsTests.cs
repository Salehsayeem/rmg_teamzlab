using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rmg.Database;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Organization.Domain;

namespace Rmg.IntegrationTests;

// Quick-login seed acceptance: a demo user per role exists and is active, each role carries its exact
// grant set, reseeding changes nothing, and the merchandiser's grants reach the issued JWT ("perm"
// claim) — proving the grant → login → token path the web quick sign-in rides on.
public class SeedGrantsTests : IntegrationTestBase
{
    // Task 1 grant sets (verbatim from the brief) + this wave's additive pdm.material.edit;
    // Admin is asserted against Seeder.Permissions.
    private static readonly string[] MerchandiserPerms =
    [
        "org.read", "pdm.material.read", "pdm.material.create", "pdm.material.edit", "pdm.style.read", "pdm.style.create",
        "pdm.style.edit", "pdm.bom.read", "pdm.bom.create", "pdm.bom.edit",
        "ord.buyer.read", "ord.buyer.create", "ord.buyer.manage",
        "ord.order.read", "ord.order.create", "ord.order.edit", "ord.order.confirm",
        "cst.costing.read", "cst.costing.create", "cst.costing.edit",
        "smp.round.read", "smp.round.create", "smp.round.edit",
        "eng.order.read", "eng.order.create", "eng.order.edit",
        "shp.shipment.read", "shp.shipment.create", "shp.shipment.edit",
        "audit.read",
    ];

    private static readonly string[] ApproverPerms =
    [
        "org.read", "pdm.material.read", "pdm.style.read", "pdm.bom.read",
        "pdm.style.approve", "pdm.bom.approve",
        "ord.buyer.read", "ord.order.read", "ord.order.confirm",
        "cst.costing.read", "cst.costing.approve",
        "smp.round.read", "smp.round.approve",
        "eng.order.read", "eng.order.release",
        "shp.shipment.read", "shp.shipment.dispatch",
        "audit.read",
    ];

    // (a) The three demo users exist and are active after seed.
    [Fact]
    public async Task Seed_CreatesActiveDemoUserPerRole()
    {
        await Seeder.SeedAsync(Db);

        foreach (var (email, displayName) in new[]
                 {
                     ("admin@tzl.demo", "Admin"),
                     ("merchandiser@tzl.demo", "Merchandiser"),
                     ("approver@tzl.demo", "Approver"),
                 })
        {
            var user = await Db.Set<AppUser>().SingleAsync(u => u.Email == email);
            Assert.Equal(displayName, user.DisplayName);
            Assert.True(user.IsActive);
        }
    }

    // (b) Exact grant sets per role.
    [Fact]
    public async Task Seed_GrantsExactPermissionSetPerRole()
    {
        await Seeder.SeedAsync(Db);

        var grants = await GrantsByRoleAsync();
        Assert.Equal(39, grants["Admin"].Count);
        Assert.Equal(Seeder.Permissions.Select(p => p.Code).ToHashSet(), grants["Admin"].ToHashSet());
        Assert.Equal(MerchandiserPerms.ToHashSet(), grants["Merchandiser"].ToHashSet());
        Assert.Equal(ApproverPerms.ToHashSet(), grants["Approver"].ToHashSet());
    }

    // (c) Re-running SeedAsync on a seeded DB changes nothing.
    [Fact]
    public async Task Reseed_IsIdempotent()
    {
        await Seeder.SeedAsync(Db);
        var users = await Db.Set<AppUser>().CountAsync();
        var roles = await Db.Set<Role>().CountAsync();
        var grants = await Db.Set<RolePermission>().CountAsync();

        await Seeder.SeedAsync(Db);

        Assert.Equal(users, await Db.Set<AppUser>().CountAsync());
        Assert.Equal(roles, await Db.Set<Role>().CountAsync());
        Assert.Equal(grants, await Db.Set<RolePermission>().CountAsync());
    }

    // The old-guard upgrade path the brief calls out: dev DBs seeded before this task hold the
    // tenant and roles but not the demo users/grants — reseeding adds exactly them (and only them).
    [Fact]
    public async Task Reseed_OnOldGuardDb_RestoresUsersAndGrants()
    {
        await Seeder.SeedAsync(Db);

        // Roll the DB back to the pre-task state: demo users, their memberships and their grants gone.
        var tenantId = await Db.Set<Tenant>().Where(t => t.Code == "TZL").Select(t => t.Id).SingleAsync();
        var demoRoleIds = await Db.Set<Role>().Where(r => r.TenantId == tenantId && r.Code != "Admin")
            .Select(r => r.Id).ToListAsync();
        Db.RemoveRange(Db.Set<AppUser>().Where(u => u.Email != "admin@tzl.demo"));
        Db.RemoveRange(Db.Set<UserRole>().Where(ur => demoRoleIds.Contains(ur.RoleId)));
        Db.RemoveRange(Db.Set<RolePermission>().Where(rp => demoRoleIds.Contains(rp.RoleId)));
        await Db.SaveChangesAsync();

        await Seeder.SeedAsync(Db);

        Assert.Equal(3, await Db.Set<AppUser>().CountAsync());
        var grants = await GrantsByRoleAsync();
        Assert.Equal(MerchandiserPerms.ToHashSet(), grants["Merchandiser"].ToHashSet());
        Assert.Equal(ApproverPerms.ToHashSet(), grants["Approver"].ToHashSet());
        Assert.Equal(Seeder.Permissions.Select(p => p.Code).ToHashSet(), grants["Admin"].ToHashSet());

        // Each demo user is a member of their role again — grants-by-role alone would pass with zero
        // memberships; only the merchandiser JWT test would notice the gap.
        var memberships = await (from user in Db.Set<AppUser>()
                                 join userRole in Db.Set<UserRole>() on user.Id equals userRole.UserId
                                 join role in Db.Set<Role>() on userRole.RoleId equals role.Id
                                 select new { user.Email, RoleCode = role.Code }).ToListAsync();
        // A user with two roles would throw ArgumentException inside ToDictionary instead of
        // failing cleanly (one-role-per-user is the seed invariant) — assert it first.
        var multiRole = memberships.GroupBy(m => m.Email).Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(m => m.RoleCode))}").ToList();
        Assert.True(multiRole.Count == 0, $"Seed violated one-role-per-user: {string.Join("; ", multiRole)}");
        Assert.Equal(new Dictionary<string, string>
        {
            ["admin@tzl.demo"] = "Admin",
            ["merchandiser@tzl.demo"] = "Merchandiser",
            ["approver@tzl.demo"] = "Approver",
        }, memberships.ToDictionary(m => m.Email, m => m.RoleCode));
    }

    // (d) Login as the merchandiser issues a token whose permission set has the order-create grant
    // but not user management.
    [Fact]
    public async Task Login_Merchandiser_TokenCarriesRoleGrants()
    {
        await Seeder.SeedAsync(Db);

        var response = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = "merchandiser@tzl.demo", password = Seeder.DefaultAdminPassword });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LoginEnvelope>();
        var perm = DecodePermClaims(body!.Data.AccessToken);
        Assert.Contains("ord.order.create", perm);
        Assert.DoesNotContain("iam.user.manage", perm);
    }

    // Grants of the TZL roles, keyed by role code (the base context carries no tenant filter).
    private async Task<Dictionary<string, List<string>>> GrantsByRoleAsync()
    {
        var tenantId = await Db.Set<Tenant>().Where(t => t.Code == "TZL").Select(t => t.Id).SingleAsync();
        var query = from role in Db.Set<Role>().Where(r => r.TenantId == tenantId)
                    join grant in Db.Set<RolePermission>() on role.Id equals grant.RoleId
                    group grant.PermissionCode by role.Code;
        return (await query.ToListAsync()).ToDictionary(g => g.Key, g => g.ToList());
    }

    // JWT payload (middle base64url segment) → "perm" claim array; no extra NuGet dependency.
    private static string[] DecodePermClaims(string token)
    {
        var payload = JsonSerializer.Deserialize<JsonElement>(Base64UrlDecode(token.Split('.')[1]));
        return payload.GetProperty("perm").EnumerateArray().Select(p => p.GetString()!).ToArray();
    }

    private static byte[] Base64UrlDecode(string segment)
    {
        var base64 = segment.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String((base64.Length % 4) switch
        {
            2 => base64 + "==",
            3 => base64 + "=",
            _ => base64,
        });
    }

    private sealed record LoginEnvelope(LoginData Data);
    private sealed record LoginData(string AccessToken, int ExpiresInSeconds, LoginUserInfo User);
    private sealed record LoginUserInfo(Guid Id, string DisplayName);
}
