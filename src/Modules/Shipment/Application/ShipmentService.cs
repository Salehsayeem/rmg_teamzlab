using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Modules.Shipment.Contracts;
// NOTE: the module segment and the aggregate share the name "Shipment" — inside the file-scoped
// Rmg.Modules.Shipment.* namespaces a bare Shipment binds to the child namespace, so the entity is
// always spelled Rmg.Modules.Shipment.Domain.Shipment here.

namespace Rmg.Modules.Shipment.Application;

// Persistence seam for shipments — same change-set-only discipline as IProductionRepository:
// writers stage, the service interleaves audit + outbox, one SaveAsync commits atomically.
public interface IShipmentRepository
{
    Task<Rmg.Modules.Shipment.Domain.Shipment[]> ListPageAsync(Guid tenantId, int take, string? afterCode, CancellationToken ct);
    Task<Rmg.Modules.Shipment.Domain.Shipment?> FindAsync(Guid tenantId, Guid id, CancellationToken ct);
    Task<Rmg.Modules.Shipment.Domain.Shipment?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct);
    Task<bool> CodeExistsAsync(Guid tenantId, string code, CancellationToken ct);
    Task AddAsync(Rmg.Modules.Shipment.Domain.Shipment shipment, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
    Task<OrdCustomerOrderRef?> CustomerOrderStatusAsync(Guid tenantId, Guid customerOrderId, CancellationToken ct);
    Task<bool> RequireMakerCheckerAsync(Guid tenantId, CancellationToken ct);
}

// Cross-module raw read model (ord.customer_order) — SqlQuery<T> binds the alias positionally.
public sealed class OrdCustomerOrderRef
{
    public string Status { get; set; } = null!;
}

// Shipments (plan rulings R-SHP-1..7): one consignment against ONE confirmed customer order (pilot
// scope — no line children; carton/pack detail and delivery_schedule reconciliation deferred).
// Create validates shape (400 per-field — code, customer order, positive cartons, non-empty
// shipment date; junk carrier/consignmentNo are per-field errors), then duplicate code (422
// SHP_SHIPMENT_CODE_TAKEN, unique index + race backstop), then the order Confirmed gate (404
// unknown / 422 ORDER_NOT_CONFIRMED — raw read via OrdCustomerOrderRef; you ship a Confirmed
// order, never a Draft). Dispatch is THE decision command: Draft→Dispatched,
// maker-checker-guarded (the creator cannot dispatch their own shipment when the tenant flag is
// on), NOT revision-guarded (xmin backstop). Deliver is operational, NOT a decision: Dispatched
// →Delivered, shp.shipment.edit-gated with NO maker-checker (the warehouse confirms receipt —
// sampling's send-by-edit rule), Delivered final. facilityId is stored + echoed but NOT a query
// boundary in the pilot (R-SHP-7 — documented on the controller). Every command emits one outbox
// row (shp.shipment.changed.v1) + one audit row (shp.shipment) in the same transaction.
public sealed class ShipmentService(IShipmentRepository shipments, IAuditWriter audit, IOutboxWriter outbox) : IShipmentApi
{
    public const string ShipmentChangedEvent = "shp.shipment.changed.v1";

    public async Task<ShipmentDto> CreateShipmentAsync(Guid tenantId, string actor, ShipmentCreateRequest request, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();
        var code = request.Code?.Trim();
        if (string.IsNullOrEmpty(code)) errors["code"] = ["Code is required."];
        if (request.CustomerOrderId == Guid.Empty) errors["customerOrderId"] = ["Customer order is required."];
        if (request.Cartons <= 0) errors["cartons"] = ["Carton count must be greater than zero."];
        if (request.ShipmentDate == default) errors["shipmentDate"] = ["Shipment date is required."];
        var carrier = request.Carrier?.Trim();
        if (carrier is not null && carrier.Length == 0) errors["carrier"] = ["Carrier must be a non-empty string."];
        var consignmentNo = request.ConsignmentNo?.Trim();
        if (consignmentNo is not null && consignmentNo.Length == 0)
            errors["consignmentNo"] = ["Consignment number must be a non-empty string."];
        if (errors.Count > 0) throw new ValidationProblem(errors);

        if (await shipments.CodeExistsAsync(tenantId, code!, ct))
            throw new BusinessRuleProblem("SHP_SHIPMENT_CODE_TAKEN", $"Shipment code '{code}' already exists.");

        var order = await shipments.CustomerOrderStatusAsync(tenantId, request.CustomerOrderId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's order — indistinguishable by design
        if (order.Status != "Confirmed")
            throw new BusinessRuleProblem("ORDER_NOT_CONFIRMED",
                $"Customer order is {order.Status}; shipments pin Confirmed orders only.");

        var now = DateTime.UtcNow;
        var shipment = new Rmg.Modules.Shipment.Domain.Shipment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code!,
            CustomerOrderId = request.CustomerOrderId,
            FacilityId = request.FacilityId, // stored + echoed only; not a query boundary in the pilot (see ShipmentController)
            Cartons = request.Cartons,
            ShipmentDate = request.ShipmentDate,
            Carrier = carrier,
            ConsignmentNo = consignmentNo,
            Status = "Draft", // command semantics: create lands in Draft at revision 1
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = actor,
        };

        await shipments.AddAsync(shipment, ct);
        await audit.WriteAsync("shp.shipment.create", "shp.shipment", shipment.Id, null,
            new { shipment.Code, shipment.CustomerOrderId, shipment.Cartons, shipment.ShipmentDate, shipment.Carrier, shipment.ConsignmentNo, shipment.Status });
        await outbox.EnqueueAsync(ShipmentChangedEvent,
            new { shipmentId = shipment.Id, code = shipment.Code, status = shipment.Status },
            shipment.Id);
        await SaveAsync(ct);

        return ToDto(shipment);
    }

    // Update a Draft consignment's fields (code immutable — ruled). Revision-guarded
    // (expectedRevision → 409 SHP_SHIPMENT_REVISION_CONFLICT, xmin backstop below); Draft-only
    // (InvalidStateProblem once dispatched); reuses the create gates — the shipment must still
    // pin a Confirmed customer order (404 unknown / 422 ORDER_NOT_CONFIRMED).
    public async Task<ShipmentDto> UpdateShipmentAsync(Guid tenantId, Guid shipmentId, string actor, ShipmentUpdateRequest request, CancellationToken ct = default)
    {
        var shipment = await shipments.FindTrackedAsync(tenantId, shipmentId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design
        // State before revision: a stale page on a non-Draft shipment is 422 INVALID_STATE, not 409.
        if (shipment.Status != "Draft")
            throw new InvalidStateProblem($"Shipment is {shipment.Status}; only Draft shipments can be edited.");
        if (shipment.Revision != request.ExpectedRevision)
            throw new RevisionConflictProblem("SHP_SHIPMENT_REVISION_CONFLICT");

        var errors = new Dictionary<string, string[]>();
        if (request.CustomerOrderId == Guid.Empty) errors["customerOrderId"] = ["Customer order is required."];
        if (request.Cartons <= 0) errors["cartons"] = ["Carton count must be greater than zero."];
        if (request.ShipmentDate == default) errors["shipmentDate"] = ["Shipment date is required."];
        var carrier = request.Carrier?.Trim();
        if (carrier is not null && carrier.Length == 0) errors["carrier"] = ["Carrier must be a non-empty string."];
        var consignmentNo = request.ConsignmentNo?.Trim();
        if (consignmentNo is not null && consignmentNo.Length == 0)
            errors["consignmentNo"] = ["Consignment number must be a non-empty string."];
        if (errors.Count > 0) throw new ValidationProblem(errors);

        var order = await shipments.CustomerOrderStatusAsync(tenantId, request.CustomerOrderId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's order — indistinguishable by design
        if (order.Status != "Confirmed")
            throw new BusinessRuleProblem("ORDER_NOT_CONFIRMED",
                $"Customer order is {order.Status}; shipments pin Confirmed orders only.");

        var now = DateTime.UtcNow;
        var before = new { shipment.CustomerOrderId, shipment.FacilityId, shipment.Cartons, shipment.ShipmentDate, shipment.Carrier, shipment.ConsignmentNo };
        shipment.Edit(request.CustomerOrderId, request.FacilityId, request.Cartons, request.ShipmentDate, carrier, consignmentNo, actor, now); // InvalidStateProblem outside Draft

        await audit.WriteAsync("shp.shipment.update", "shp.shipment", shipment.Id, before,
            new { shipment.CustomerOrderId, shipment.FacilityId, shipment.Cartons, shipment.ShipmentDate, shipment.Carrier, shipment.ConsignmentNo });
        await outbox.EnqueueAsync(ShipmentChangedEvent,
            new { shipmentId = shipment.Id, code = shipment.Code, status = shipment.Status },
            shipment.Id);
        await SaveAsync(ct);

        return ToDto(shipment);
    }

    // Dispatch: the decision — maker-checker-guarded (the creator cannot dispatch their own
    // shipment when the tenant flag is on), Draft-only, xmin-backstopped. NOT revision-guarded
    // (R-SHP-3).
    public async Task<ShipmentDto> DispatchShipmentAsync(Guid tenantId, Guid shipmentId, string actor, CancellationToken ct = default)
    {
        var shipment = await shipments.FindTrackedAsync(tenantId, shipmentId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design

        if (await shipments.RequireMakerCheckerAsync(tenantId, ct) && shipment.CreatedBy == actor)
            throw new BusinessRuleProblem("MAKER_CHECKER_VIOLATION", "Maker-checker is on: the creator cannot dispatch this shipment.");

        var statusBefore = shipment.Status;
        var now = DateTime.UtcNow;
        shipment.Dispatch(actor, now); // InvalidStateProblem outside Draft

        await audit.WriteAsync("shp.shipment.dispatch", "shp.shipment", shipment.Id,
            new { status = statusBefore }, new { status = shipment.Status, shipment.DispatchedAtUtc });
        await outbox.EnqueueAsync(ShipmentChangedEvent,
            new { shipmentId = shipment.Id, code = shipment.Code, status = shipment.Status },
            shipment.Id);
        await SaveAsync(ct);

        return ToDto(shipment);
    }

    // Deliver: the warehouse confirms receipt — operational, NOT a decision (R-SHP-3):
    // Dispatched-only, shp.shipment.edit-gated upstream, NO maker-checker, Delivered final.
    public async Task<ShipmentDto> DeliverShipmentAsync(Guid tenantId, Guid shipmentId, string actor, CancellationToken ct = default)
    {
        var shipment = await shipments.FindTrackedAsync(tenantId, shipmentId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design

        var statusBefore = shipment.Status;
        var now = DateTime.UtcNow;
        shipment.Deliver(actor, now); // InvalidStateProblem outside Dispatched

        await audit.WriteAsync("shp.shipment.deliver", "shp.shipment", shipment.Id,
            new { status = statusBefore }, new { status = shipment.Status, shipment.DeliveredAtUtc });
        await outbox.EnqueueAsync(ShipmentChangedEvent,
            new { shipmentId = shipment.Id, code = shipment.Code, status = shipment.Status },
            shipment.Id);
        await SaveAsync(ct);

        return ToDto(shipment);
    }

    public async Task<(ShipmentDto[] Shipments, PageMeta Meta)> ListShipmentsAsync(Guid tenantId, int pageSize, string? cursor, CancellationToken ct = default)
    {
        // Keyset pagination on the tenant-scoped code: the cursor is the last page's last code.
        var (size, afterCode) = Page.Normalize(pageSize, cursor);
        var rows = await shipments.ListPageAsync(tenantId, size + 1, afterCode, ct);
        var page = rows.Take(size).ToArray();
        string? nextCursor = rows.Length > size ? page[^1].Code : null;
        return (page.Select(ToDto).ToArray(), new PageMeta(size, nextCursor, null));
    }

    public async Task<ShipmentDto?> FindShipmentAsync(Guid tenantId, Guid id, CancellationToken ct = default)
    {
        var shipment = await shipments.FindAsync(tenantId, id, ct);
        return shipment is null ? null : ToDto(shipment); // unknown or other tenant's id — indistinguishable
    }

    private static ShipmentDto ToDto(Rmg.Modules.Shipment.Domain.Shipment shipment) =>
        new(shipment.Id, shipment.Code, shipment.CustomerOrderId, shipment.FacilityId, shipment.Cartons,
            shipment.ShipmentDate, shipment.Carrier, shipment.ConsignmentNo, shipment.Status,
            shipment.Revision, shipment.DispatchedAtUtc, shipment.DeliveredAtUtc);

    // xmin optimistic concurrency: a lost race surfaces as DbUpdateConcurrencyException → 409
    // SHP_SHIPMENT_REVISION_CONFLICT (aggregate-specific stable code).
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await shipments.SaveAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new RmgProblemException("SHP_SHIPMENT_REVISION_CONFLICT", "Conflict.", 409,
                Detail: "The shipment was modified by someone else — reload and retry.");
        }
    }
}
