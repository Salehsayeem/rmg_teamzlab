using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rmg.BuildingBlocks.Auth;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.Organization.Application;
using Rmg.Modules.Organization.Contracts;

namespace Rmg.Api.Controllers;

// ORG module endpoints — the module API is ctor-injected from the DI composition root
// (FacilityConfig.AddOrganizationApi, applied in Program.cs).
[ApiController]
[Authorize]
[Route("api/v1/org")]
public sealed class OrgController(IOrganizationApi api, ProvisioningService provisioning, TenantService tenants,
    IJwtIssuer issuer, ITenantContext tenant) : ControllerBase
{
    [HttpGet("facilities")]
    [RequirePerm("org.read")]
    public async Task<IActionResult> Facilities(CancellationToken ct) =>
        Ok(Envelope<FacilityDto[]>.Of(await api.ListFacilitiesAsync(ct)));

    // Another tenant's id is filtered out — indistinguishable from a missing row: 404 NOT_FOUND.
    [HttpGet("facilities/{id:guid}")]
    [RequirePerm("org.read")]
    public async Task<IActionResult> Facility(Guid id, CancellationToken ct) =>
        Ok(Envelope<FacilityDto>.Of(await api.FindFacilityAsync(id, ct) ?? throw new NotFoundProblem()));

    // Self-serve signup: anonymous BY DESIGN — TenantResolutionMiddleware passes unauthenticated
    // requests through and [AllowAnonymous] overrides the class-level [Authorize]. Rate limiting is
    // the global bucket (AuthEndpointsMap precedent). Provision + mint the session in one call.
    [HttpPost("tenants/signup")]
    [AllowAnonymous]
    public async Task<IActionResult> Signup(SignupRequest request, CancellationToken ct)
    {
        var account = await provisioning.ProvisionAsync(request, ct);
        var (token, expires) = await issuer.IssueAsync(account.Admin, account.AllPermissionCodes, account.AdminRoleCodes, account.Tenant.Name);
        return Ok(Envelope<LoginResult>.Of(new LoginResult(token, expires, new LoginUserSummary(account.Admin.Id, account.Admin.DisplayName))
        {
            VerifyUrl = account.VerifyUrl, // dev-mode one-time link (spec); login responses leave it unset
        }));
    }

    // Prefill read (5R-a): same gate as the PUT — the editor reads before it writes.
    [HttpGet("tenants/current")]
    [RequirePerm("org.settings.manage")]
    public async Task<ActionResult<Envelope<TenantDto>>> CurrentTenant(CancellationToken ct) =>
        Ok(Envelope<TenantDto>.Of(await tenants.GetSettingsAsync(tenant.TenantId!.Value, ct)));

    // Tenant settings (spec 2026-12-08): the caller's own tenant, behind the wave's only new
    // catalogue code (Admin-only via AllCodes). Field errors are 400 VALIDATION_FAILED (house truth).
    [HttpPut("tenants/current")]
    [RequirePerm("org.settings.manage")]
    public async Task<ActionResult<Envelope<TenantDto>>> UpdateTenantSettings([FromBody] TenantUpdateRequest request, CancellationToken ct) =>
        Ok(Envelope<TenantDto>.Of(await tenants.UpdateSettingsAsync(tenant.TenantId!.Value, Actor, request, ct)));

    // TenantResolutionMiddleware guarantees tid/sub for authenticated requests.
    private string Actor => tenant.UserId?.ToString() ?? "org-api";
}
