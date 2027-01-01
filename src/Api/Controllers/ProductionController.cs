using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rmg.BuildingBlocks.Auth;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.Production.Contracts;

namespace Rmg.Api.Controllers;

// Production pilot slice: the production-order command surface (backend-only wave — screens come
// later per the owner's ordering). The module API is ctor-injected from the DI composition root
// (ProductionConfig.AddProductionApi, applied in Program.cs) — SamplingController discipline.
//
// KNOWN LIMITATION (plan Review Focus 5, R-ENG-7): facilityId is stored and echoed but NOT
// enforced as a query filter in this pilot — the tenant is the boundary; facility-level scoping
// arrives with floor execution. Not a silent gap: ledgered here and on the service.
[ApiController]
[Authorize]
[Route("api/v1/eng")]
public sealed class ProductionController(IProductionApi api, ITenantContext tenant) : ControllerBase
{
    [HttpGet("production-orders")]
    [RequirePerm("eng.order.read")]
    public async Task<IActionResult> ProductionOrders(int pageSize = 20, string? cursor = null, CancellationToken ct = default)
    {
        var (orders, meta) = await api.ListProductionOrdersAsync(tenant.TenantId!.Value, pageSize, cursor, ct);
        return Ok(Envelope<ProductionOrderDto[]>.Of(orders, meta));
    }

    // Another tenant's id is filtered out — indistinguishable from a missing row: 404 NOT_FOUND.
    [HttpGet("production-orders/{id:guid}")]
    [RequirePerm("eng.order.read")]
    public async Task<IActionResult> ProductionOrder(Guid id, CancellationToken ct) =>
        Ok(Envelope<ProductionOrderDto>.Of(await api.FindProductionOrderAsync(tenant.TenantId!.Value, id, ct)
            ?? throw new NotFoundProblem()));

    // The order's material list (R-ENG-1): the lines the release captured, or — while Draft — a
    // preview of what it will capture. A read only: no endpoint updates or deletes a snapshot. Rides
    // eng.order.read (the order's own read code; the catalogue does not grow). 404 as above.
    [HttpGet("production-orders/{id:guid}/bom")]
    [RequirePerm("eng.order.read")]
    public async Task<IActionResult> ProductionOrderBom(Guid id, CancellationToken ct) =>
        Ok(Envelope<ProductionBomDto>.Of(await api.FindProductionOrderBomAsync(tenant.TenantId!.Value, id, ct)
            ?? throw new NotFoundProblem()));

    [HttpPost("production-orders")]
    [RequirePerm("eng.order.create")]
    public async Task<IActionResult> CreateProductionOrder([FromBody] ProductionOrderCreateRequest request, CancellationToken ct)
    {
        var order = await api.CreateProductionOrderAsync(tenant.TenantId!.Value, Actor, request, ct);
        return StatusCode(StatusCodes.Status201Created, Envelope<ProductionOrderDto>.Of(order));
    }

    [HttpPut("production-orders/{id:guid}")]
    [RequirePerm("eng.order.edit")]
    public async Task<IActionResult> UpdateProductionOrder(Guid id, [FromBody] ProductionOrderUpdateRequest request, CancellationToken ct)
    {
        var order = await api.UpdateProductionOrderAsync(tenant.TenantId!.Value, id, Actor, request, ct);
        return Ok(Envelope<ProductionOrderDto>.Of(order));
    }

    // Release is the single decision command: eng.order.release-gated; no [Idempotent] — decisions
    // are xmin-guarded only (ruling R-ENG-3, mirroring sampling's approve/reject). It needs a Released
    // BOM on the pinned version (422 NO_RELEASED_BOM) and captures that BOM as the order's material
    // list in the same transaction.
    [HttpPost("production-orders/{id:guid}/release")]
    [RequirePerm("eng.order.release")]
    public async Task<IActionResult> ReleaseProductionOrder(Guid id, CancellationToken ct) =>
        Ok(Envelope<ProductionOrderDto>.Of(await api.ReleaseProductionOrderAsync(tenant.TenantId!.Value, id, Actor, ct)));

    // TenantResolutionMiddleware guarantees tid/sub for authenticated requests.
    private string Actor => tenant.UserId?.ToString() ?? "eng-api";
}
