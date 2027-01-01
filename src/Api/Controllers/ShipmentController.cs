using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rmg.BuildingBlocks.Auth;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.Shipment.Contracts;

namespace Rmg.Api.Controllers;

// Shipment pilot slice: the consignment command surface (backend-only wave — screens come later
// per the owner's ordering). The module API is ctor-injected from the DI composition root
// (ShipmentConfig.AddShipmentApi, applied in Program.cs) — ProductionController discipline.
//
// KNOWN LIMITATION (plan Review Focus, R-SHP-7): facilityId is stored and echoed but NOT enforced
// as a query filter in this pilot — the tenant is the boundary; facility-level scoping arrives with
// floor execution. Not a silent gap: ledgered here and on the service.
//
// KNOWN LIMITATION (plan ruling R-SHP-1, 2026-12-31): the pack list is optional. A shipment that
// has no lines is a totals-only consignment and dispatches on its carton count alone — kept for
// the pilot's seeded and in-flight data. Only a shipment WITH lines is reconciled at dispatch.
//
// Gate map (R-SHP-4): dispatch is the decision command (shp.shipment.dispatch); deliver is
// operational — the warehouse confirms receipt — so it rides shp.shipment.edit with no
// maker-checker (sampling's send-by-edit rule); no [Idempotent] on either — commands are
// xmin-guarded only (ruling R-SHP-3). The pack list adds no code: its read model rides
// shp.shipment.read and its replace rides shp.shipment.edit.
[ApiController]
[Authorize]
[Route("api/v1/shp")]
public sealed class ShipmentController(IShipmentApi api, ITenantContext tenant) : ControllerBase
{
    [HttpGet("shipments")]
    [RequirePerm("shp.shipment.read")]
    public async Task<IActionResult> Shipments(int pageSize = 20, string? cursor = null, CancellationToken ct = default)
    {
        var (shipments, meta) = await api.ListShipmentsAsync(tenant.TenantId!.Value, pageSize, cursor, ct);
        return Ok(Envelope<ShipmentDto[]>.Of(shipments, meta));
    }

    // Another tenant's id is filtered out — indistinguishable from a missing row: 404 NOT_FOUND.
    [HttpGet("shipments/{id:guid}")]
    [RequirePerm("shp.shipment.read")]
    public async Task<IActionResult> Shipment(Guid id, CancellationToken ct) =>
        Ok(Envelope<ShipmentDto>.Of(await api.FindShipmentAsync(tenant.TenantId!.Value, id, ct)
            ?? throw new NotFoundProblem()));

    [HttpPost("shipments")]
    [RequirePerm("shp.shipment.create")]
    public async Task<IActionResult> CreateShipment([FromBody] ShipmentCreateRequest request, CancellationToken ct)
    {
        var shipment = await api.CreateShipmentAsync(tenant.TenantId!.Value, Actor, request, ct);
        return StatusCode(StatusCodes.Status201Created, Envelope<ShipmentDto>.Of(shipment));
    }

    // Field edits on a Draft consignment (code immutable post-create): shp.shipment.edit-gated
    // (the operational gate — deliver rides it too), revision-guarded (409
    // SHP_SHIPMENT_REVISION_CONFLICT); not [Idempotent] — xmin/revision-guarded only (R-SHP-3).
    [HttpPut("shipments/{id:guid}")]
    [RequirePerm("shp.shipment.edit")]
    public async Task<IActionResult> UpdateShipment(Guid id, [FromBody] ShipmentUpdateRequest request, CancellationToken ct) =>
        Ok(Envelope<ShipmentDto>.Of(await api.UpdateShipmentAsync(tenant.TenantId!.Value, id, Actor, request, ct)));

    // Pack list read model (R-SHP-1): the lines plus every ordered size the editor may offer —
    // every status, so the card reads the same after dispatch. Same 404 rule as the shipment read.
    [HttpGet("shipments/{id:guid}/pack-list")]
    [RequirePerm("shp.shipment.read")]
    public async Task<IActionResult> PackList(Guid id, CancellationToken ct) =>
        Ok(Envelope<ShipmentPackListDto>.Of(await api.FindPackListAsync(tenant.TenantId!.Value, id, ct)
            ?? throw new NotFoundProblem()));

    // Pack list replace (R-SHP-1): the whole list in one body, Draft-only, revision-guarded like
    // the field edit (state checked before revision); answers the read model.
    [HttpPut("shipments/{id:guid}/pack-list")]
    [RequirePerm("shp.shipment.edit")]
    public async Task<IActionResult> UpdatePackList(Guid id, [FromBody] ShipmentPackListUpdateRequest request, CancellationToken ct) =>
        Ok(Envelope<ShipmentPackListDto>.Of(await api.UpdatePackListAsync(tenant.TenantId!.Value, id, Actor, request, ct)));

    // Dispatch is THE decision command: shp.shipment.dispatch-gated, maker-checker-guarded (R-SHP-3).
    [HttpPost("shipments/{id:guid}/dispatch")]
    [RequirePerm("shp.shipment.dispatch")]
    public async Task<IActionResult> DispatchShipment(Guid id, CancellationToken ct) =>
        Ok(Envelope<ShipmentDto>.Of(await api.DispatchShipmentAsync(tenant.TenantId!.Value, id, Actor, ct)));

    // Deliver is operational (shp.shipment.edit — sampling's send-by-edit rule): the warehouse
    // confirms receipt; no maker-checker, Delivered final (R-SHP-3).
    [HttpPost("shipments/{id:guid}/deliver")]
    [RequirePerm("shp.shipment.edit")]
    public async Task<IActionResult> DeliverShipment(Guid id, CancellationToken ct) =>
        Ok(Envelope<ShipmentDto>.Of(await api.DeliverShipmentAsync(tenant.TenantId!.Value, id, Actor, ct)));

    // TenantResolutionMiddleware guarantees tid/sub for authenticated requests.
    private string Actor => tenant.UserId?.ToString() ?? "shp-api";
}
