using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Rmg.Api;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Auth;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Outbox;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Database;
using Rmg.Modules.Costing.Infrastructure;
using Rmg.Modules.Sampling.Infrastructure;
using Rmg.Modules.Identity.Application;
using Rmg.Modules.Identity.Infrastructure;
using Rmg.Modules.Merchandising.Infrastructure;
using Rmg.Modules.Organization.Application;
using Rmg.Modules.Organization.Infrastructure;
using Rmg.Modules.ProductEngineering.Infrastructure;
using Rmg.Modules.Production.Infrastructure;
using Rmg.Modules.Shipment.Infrastructure;

// Local config comes from the gitignored .env (connection string, JWT key, seed password, ports).
// RMG_ENV_FILE wins when set (isolated boots: smoke/E2E scratch runs); otherwise walk up from cwd.
// The walk-up is needed because dotnet run / dotnet-ef launch with cwd = project dir, not repo root.
var envFile = Environment.GetEnvironmentVariable("RMG_ENV_FILE");
if (envFile is not null)
{
    DotNetEnv.Env.Load(envFile);
}
else
{
    for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
    {
        if (!File.Exists(Path.Combine(dir.FullName, ".env"))) continue;
        DotNetEnv.Env.Load(Path.Combine(dir.FullName, ".env"));
        break;
    }
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();

// ── R-2: JWT auth, permission policies, tenant context, login rate limit (Task 4) ──────────
var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("Jwt:Key is not configured (set env Jwt__Key, ≥32 chars).");
if (jwtKey.Length < 32)
    throw new InvalidOperationException("Jwt:Key must be at least 32 characters.");

builder.Services.AddDbContext<RmgDbContext>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddSingleton<IJwtIssuer>(new JwtIssuer(jwtKey));
builder.Services.AddScoped<IAuthUserStore, AuthUserStore>();
builder.Services.AddScoped<IOrganizationProvisioningStore, OrganizationProvisioningStore>();
builder.Services.AddScoped<ProvisioningService>(sp => new ProvisioningService(
    sp.GetRequiredService<IOrganizationProvisioningStore>(),
    builder.Configuration["Invite:AcceptBaseUrl"] ?? "http://localhost:3101"));
builder.Services.AddScoped<LoginService>();
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
// Wave 3 item 3: one global bucket replaces the per-endpoint "login" policy. Partitioned by
// principal — anonymous traffic keeps the login-tier per-IP fixed window (brute-force cap),
// authenticated traffic gets a per-user token bucket. Limits are config-readable so suites can
// shrink them; the authenticated defaults (600 burst / 600 per min) sit far above the E2E
// suite's ~270 requests/min worst case for one user.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = async (ctx, _) => await ProblemJson.WriteAsync(
        ctx.HttpContext, StatusCodes.Status429TooManyRequests, "RATE_LIMITED", "Too Many Requests");
    var anonPerMinute = builder.Configuration.GetValue("RateLimiting:AnonymousPerMinute", 10);
    var tokenLimit = builder.Configuration.GetValue("RateLimiting:AuthenticatedTokenLimit", 600);
    var tokensPerMinute = builder.Configuration.GetValue("RateLimiting:AuthenticatedTokensPerMinute", 600);
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
    {
        var sub = http.User.FindFirst("sub")?.Value;
        if (sub is not null)
            return RateLimitPartition.GetTokenBucketLimiter($"user:{sub}", _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = tokenLimit,
                TokensPerPeriod = tokensPerMinute,
                ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            });
        return RateLimitPartition.GetFixedWindowLimiter(
            $"ip:{http.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = anonPerMinute, Window = TimeSpan.FromMinutes(1) });
    });
});
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false; // keep claim types verbatim: sub/tid/fid/perm
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = JwtIssuer.TokenIssuer,
            ValidAudience = JwtIssuer.TokenAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        };
        o.Events = new JwtBearerEvents
        {
            OnChallenge = async ctx =>
            {
                ctx.HandleResponse();
                await ProblemJson.WriteAsync(ctx.HttpContext, StatusCodes.Status401Unauthorized, "UNAUTHENTICATED", "Unauthorized");
            },
            OnForbidden = ctx => ProblemJson.WriteAsync(ctx.HttpContext, StatusCodes.Status403Forbidden, "PERMISSION_DENIED", "Forbidden"),
        };
    });
builder.Services.AddAuthorization();
// ───────────────────────────────────────────────────────────────────────────────────────────

// BEGIN T6 (additive block): audit + outbox writers resolve the request's DbContext/tenant context.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAuditWriter, AuditWriter>();
builder.Services.AddScoped<IOutboxWriter, OutboxWriter>();
// Wave 1 audit viewer: read side of the audit trail (Database-project seam, like IAuthUserStore).
builder.Services.AddScoped<IAuditEventReader, AuditEventReader>();
// END T6

// ── Task 7 (guard): tenant-scoped context carries the TenantEntity query filter for the guard
// probes; the [Idempotent] filter stores/replays via the context's base type (the Idempotency project
// cannot see the Database project), forwarded to the same scoped instance. ──
builder.Services.AddDbContext<TenantScopedDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
// writers, probes and the [Idempotent] filter resolve the ambient context by its base type —
// forwarded to the same scoped, tenant-filtered instance (one SaveChanges = atomic business+outbox).
builder.Services.AddScoped<DbContext>(sp => sp.GetRequiredService<TenantScopedDbContext>());

// ── W1 merge: module DI composition roots — controllers receive ctor-injected module services
// (replaces FacilityConfig.CreateApi and IamController's per-request property getters). ──
builder.Services.AddOrganizationApi();
builder.Services.AddIamApi();
// Invite/verification dev-mode links point at the web app's public pages; the base URL is
// configuration-overridable (Invite:AcceptBaseUrl, e.g. Invite__AcceptBaseUrl) with the dev default.
builder.Services.AddScoped<InviteService>(sp => new InviteService(
    sp.GetRequiredService<IInviteRepository>(),
    sp.GetRequiredService<IAuditWriter>(),
    sp.GetRequiredService<IOutboxWriter>(),
    builder.Configuration["Invite:AcceptBaseUrl"] ?? "http://localhost:3101"));

// BEGIN Task 10 (ORD): buyer module DI composition (MerchandisingConfig).
builder.Services.AddMerchandisingApi();
// END Task 10 (ORD)

// BEGIN Task 11 (PDM): material master + uom — controllers receive ctor-injected module services
// (mirrors the W1 module composition blocks above).
builder.Services.AddPdmApi();
// END Task 11

// BEGIN Costing pilot slice (2026-11-30): cost sheets — controllers receive ctor-injected module
// services (CostingConfig.AddCostingApi, mirroring AddPdmApi above).
builder.Services.AddCostingApi();
// END

// BEGIN Sampling pilot slice (2026-11-30): sampling rounds — controllers receive ctor-injected
// module services (SamplingConfig.AddSamplingApi, mirroring AddCostingApi above).
builder.Services.AddSamplingApi();
// END

// BEGIN Production pilot slice (2026-11-30): production orders — controllers receive ctor-injected
// module services (ProductionConfig.AddProductionApi, mirroring AddSamplingApi above).
builder.Services.AddProductionApi();
// END

// BEGIN Shipment pilot slice (2026-12-01): shipments — controllers receive ctor-injected module
// services (ShipmentConfig.AddShipmentApi, mirroring AddProductionApi above).
builder.Services.AddShipmentApi();
// END

// Global search (2026-12-31): the fan-out service over every module's ISearchSource — each
// module registers its sources in its own composition root above (BuildingBlocks/Common/Search.cs).
builder.Services.AddScoped<ISearchApi, SearchService>();
// END

// ── Controller seam (controller-authored, P-12): module endpoints are MVC controllers in
// src/Api/Controllers (plan convention) — discovered from the entry assembly. ──
builder.Services.AddControllers();

// BEGIN Task 15 (contract): OpenAPI export — AddEndpointsApiExplorer surfaces the minimal-API login
// endpoint through ApiExplorer alongside the MVC controllers, so OpenApiExport.cs can generate the
// whole pilot document (the pinned stack carries no Microsoft.AspNetCore.OpenApi package; the
// generator walks ApiExplorer instead). GET /openapi/v1.json is mapped Development-only after
// MapControllers; scripts/export-openapi.ps1 snapshots the document into
// contracts/openapi/openapi.json, and tests/Contract asserts the live document matches it.
builder.Services.AddEndpointsApiExplorer();
// END Task 15

var app = builder.Build();

app.UseExceptionHandler();
app.UseMiddleware<CorrelationMiddleware>();
app.UseAuthentication();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/", () => "Hello World!");
app.MapAuthEndpoints();

// Throwaway probe endpoint groups (Task 4/7 diagnostics — see the class comments): Development-only
// registration, so none of them can ever serve on a non-Development boot (mirrors the OpenAPI gate below).
if (app.Environment.IsDevelopment())
{
    app.MapDevProbeEndpoints();
    app.MapAuthProbeEndpoints();
    app.MapGuardProbeEndpoints();
}
// BEGIN Task 14 (ORD): [Idempotent] confirm — an endpoint filter reaches MVC actions only through
// the MapControllers convention builder (docs: "Register a filter on controller actions"); the
// filter self-gates on the [Idempotent] metadata, so nothing else changes behavior.
app.MapControllers().AddEndpointFilter<Microsoft.AspNetCore.Builder.ControllerActionEndpointConventionBuilder,
    Rmg.BuildingBlocks.Idempotency.IdempotencyFilter>();
// END Task 14 (ORD)

// BEGIN Task 15 (contract): Development-only OpenAPI document (see the Task 15 block at AddControllers).
if (app.Environment.IsDevelopment())
    app.MapOpenApiExport();
// END Task 15

// ── Task 7 (guard): TenantEntity's query filter reads the ambient tenant — mirror it from
// ITenantContext once TenantResolutionMiddleware has populated it — plus the guard probe endpoints.
// Keyed POST bodies are buffered here because the minimal-API pipeline drains the request body
// before [Idempotent] filters run; the filter hashes the captured bytes. ──
app.Use(async (context, next) =>
{
    TenantEntity.SetAmbientTenant(context.RequestServices.GetRequiredService<ITenantContext>().TenantId);

    if (HttpMethods.IsPost(context.Request.Method)
        && context.Request.Headers.ContainsKey("Idempotency-Key"))
    {
        context.Request.EnableBuffering();
        using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true);
        context.Items[Rmg.BuildingBlocks.Idempotency.IdempotencyFilter.RequestBodyItemKey] = await reader.ReadToEndAsync();
        context.Request.Body.Position = 0;
    }

    await next(context);
});

if (app.Environment.IsDevelopment())
{
    var connectionString = builder.Configuration.GetConnectionString("Default");
    if (!string.IsNullOrEmpty(connectionString))
    {
        // Dev convenience: make sure the pilot seed exists on boot (idempotent); run
        // `dotnet run --project src/Database -- reset` for a fresh schema first.
        await using var db = new RmgDbContext(new DbContextOptionsBuilder<RmgDbContext>()
            .UseNpgsql(connectionString)
            .Options);
        await Seeder.SeedAsync(db, builder.Configuration["Seed:AdminPassword"] ?? Seeder.DefaultAdminPassword);
        // BEGIN Task 14 (ORD): spec §8 demo dataset — browser-ready buyer/style/BOM/order after boot.
        // Any applied migration means the single-migration schema exists (the reset path always
        // migrates first); DemoSeedAsync self-skips when the demo order is already present.
        var appliedMigrations = await db.Database.GetAppliedMigrationsAsync();
        if (appliedMigrations.Any())
            await Seeder.DemoSeedAsync(db);
        // END Task 14 (ORD)

        // BEGIN Costing pilot slice (2026-11-30): CST-001 demo sheet — only when the costing
        // migration has actually been applied on THIS database (an old dev DB pre-dating costing
        // has history rows but no costing tables; the seed must never crash the boot).
        if (appliedMigrations.Contains("99991231235960_003_CostingFks"))
            await Seeder.DemoCostingSeedAsync(db);
        if (appliedMigrations.Contains("99991231235961_004_SamplingFks"))
            await Seeder.DemoSamplingSeedAsync(db);
        // BEGIN Production pilot slice (2026-11-30): PRO-001 demo order — only when the production
        // migration has actually been applied on THIS database (the sampling guard's precedent).
        if (appliedMigrations.Contains("99991231235962_005_ProductionFks"))
            await Seeder.DemoProductionSeedAsync(db);
        // END

        // BEGIN Shipment pilot slice (2026-12-01): SHP-001 demo consignment — only when the
        // shipment migration has actually been applied on THIS database (the production guard's
        // precedent).
        if (appliedMigrations.Contains("99991231235963_006_ShipmentFks"))
            await Seeder.DemoShipmentSeedAsync(db);
        // Shipment pack lists (2026-12-31): the lines on SHP-001 — gated on the migration that
        // creates shipment_line, the same way, so the boot never touches a table that is not there.
        if (appliedMigrations.Contains("20270101164251_IamConcurrencyIndexShipmentLineBomSnapshot"))
            await Seeder.DemoShipmentPackListSeedAsync(db);
        // END
    }
}

app.Run();

public partial class Program;
