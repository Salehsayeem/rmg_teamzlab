using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rmg.BuildingBlocks.Auth;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.Costing.Contracts;

namespace Rmg.Api.Controllers;

// Costing pilot slice: cost-sheet create/read surface (submit/approve arrive with the lifecycle
// task). The module API is ctor-injected from the DI composition root (CostingConfig.AddCostingApi,
// applied in Program.cs) — BomsController discipline.
[ApiController]
[Authorize]
[Route("api/v1/cst")]
public sealed class CostingController(ICostingApi api, ITenantContext tenant) : ControllerBase
{
    [HttpGet("cost-sheets")]
    [RequirePerm("cst.costing.read")]
    public async Task<IActionResult> CostSheets(int pageSize = 20, string? cursor = null, CancellationToken ct = default)
    {
        var (sheets, meta) = await api.ListCostSheetsAsync(tenant.TenantId!.Value, pageSize, cursor, ct);
        return Ok(Envelope<CostSheetDto[]>.Of(sheets, meta));
    }

    // Another tenant's id is filtered out — indistinguishable from a missing row: 404 NOT_FOUND.
    [HttpGet("cost-sheets/{id:guid}")]
    [RequirePerm("cst.costing.read")]
    public async Task<IActionResult> CostSheet(Guid id, CancellationToken ct) =>
        Ok(Envelope<CostSheetDto>.Of(await api.FindCostSheetAsync(tenant.TenantId!.Value, id, ct)
            ?? throw new NotFoundProblem()));

    [HttpPost("cost-sheets")]
    [RequirePerm("cst.costing.create")]
    public async Task<IActionResult> CreateCostSheet([FromBody] CostSheetCreateRequest request, CancellationToken ct)
    {
        var sheet = await api.CreateCostSheetAsync(tenant.TenantId!.Value, Actor, request, ct);
        return StatusCode(StatusCodes.Status201Created, Envelope<CostSheetDto>.Of(sheet));
    }

    // TenantResolutionMiddleware guarantees tid/sub for authenticated requests.
    private string Actor => tenant.UserId?.ToString() ?? "cst-api";
}
