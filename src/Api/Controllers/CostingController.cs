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

    [HttpPost("cost-sheets/{id:guid}/submit")]
    [RequirePerm("cst.costing.edit")]
    public async Task<IActionResult> SubmitCostSheet(Guid id, CancellationToken ct) =>
        Ok(Envelope<CostSheetDto>.Of(await api.SubmitCostSheetAsync(tenant.TenantId!.Value, id, Actor, ct)));

    // The retryable money moment: [Idempotent] replays the stored 2xx for a repeated key (the
    // endpoint filter self-gates on this metadata). The handler MUST return IResult — and
    // Results.Json like the order confirm, whose serializer contract the replay test pins;
    // Results.Ok bypasses the MVC envelope casing (KeyNotFound 'data' — learned the hard way).
    [HttpPost("cost-sheets/{id:guid}/approve")]
    [RequirePerm("cst.costing.approve")]
    [Rmg.BuildingBlocks.Idempotency.Idempotent]
    public async Task<IResult> ApproveCostSheet(Guid id, [FromBody] CostSheetApproveRequest request, CancellationToken ct) =>
        Results.Json(Envelope<CostSheetDto>.Of(await api.ApproveCostSheetAsync(tenant.TenantId!.Value, id, Actor, request, ct)));

    // TenantResolutionMiddleware guarantees tid/sub for authenticated requests.
    private string Actor => tenant.UserId?.ToString() ?? "cst-api";
}
