using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Modules.Shipment.Contracts;
using Rmg.Modules.Shipment.Domain;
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
    // Pack list (plan ruling R-SHP-1): the shipment's line rows, in line order.
    Task<ShipmentLine[]> LinesForAsync(Guid tenantId, Guid shipmentId, CancellationToken ct);
    /// <summary>Swaps the shipment's whole pack list inside the caller's SaveChanges.</summary>
    Task ReplaceLinesAsync(Guid tenantId, Guid shipmentId, ShipmentLine[] lines, CancellationToken ct);
    /// <summary>Per packed size, what the order's shipments other than <c>excludeShipmentId</c> hold — every status.</summary>
    Task<PackedCell[]> PackedOnOtherShipmentsAsync(Guid tenantId, Guid customerOrderId, Guid excludeShipmentId, CancellationToken ct);
    // Cross-module raw read — ord.order_line ⋈ ord.size_quantity with pdm.style (ruling W2-b).
    Task<OrdOrderCell[]> OrderCellsAsync(Guid tenantId, Guid customerOrderId, CancellationToken ct);
}

// Cross-module raw read model (ord.customer_order) — SqlQuery<T> binds the alias positionally.
public sealed class OrdCustomerOrderRef
{
    public string Status { get; set; } = null!;
}

// Cross-module raw read model: one ordered (color, size) cell of an order line. Property names map
// the SQL column aliases — SqlQuery<T> binds them positionally (OrdCustomerOrderRef pattern).
public sealed class OrdOrderCell
{
    public Guid OrderLineId { get; set; }
    public int OrderLineNo { get; set; }
    public string StyleCode { get; set; } = null!;
    public string ColorCode { get; set; } = null!;
    public string SizeCode { get; set; } = null!;
    public decimal OrderedQty { get; set; }
}

// What one size adds up to on the order's other shipments.
public sealed record PackedCell(Guid OrderLineId, string ColorCode, string SizeCode, decimal Qty);

// Service-private shapes for the pack-list gates.
internal sealed record OverAllocation(int Index, int LineNo, string ColorCode, string SizeCode, decimal Qty, decimal OrderedQty, decimal AllocatedQty);

// A request row that passed the shape gate, with its position in the request.
internal readonly record struct PackRow(int Index, Guid OrderLineId, string ColorCode, string SizeCode, int Cartons, int UnitsPerCarton);

// Shipments (plan rulings R-SHP-1..7): one consignment against ONE confirmed customer order.
// Create validates shape (400 per-field — code, customer order, positive cartons, non-empty
// shipment date; junk carrier/consignmentNo are per-field errors), then duplicate code (422
// SHP_SHIPMENT_CODE_TAKEN, unique index + race backstop), then the order Confirmed gate (404
// unknown / 422 ORDER_NOT_CONFIRMED — raw read via OrdCustomerOrderRef; you ship a Confirmed
// order, never a Draft). Dispatch is THE decision command: Draft→Dispatched,
// maker-checker-guarded (the creator cannot dispatch their own shipment when the tenant flag is
// on), NOT revision-guarded (xmin backstop). Deliver is operational, NOT a decision: Dispatched
// →Delivered, shp.shipment.edit-gated with NO maker-checker (the warehouse confirms receipt —
// sampling's send-by-edit rule), Delivered final. facilityId is stored + echoed but NOT a query
// boundary in the pilot (R-SHP-7 — documented on the controller).
//
// Pack list (R-SHP-1's deferred part, 2026-12-31): a consignment may carry line-level detail —
// one row per packed (order line, color, size) — replaced whole while Draft, revision-guarded.
// The invariant (spec SHP-0161/0162/0168) "Shipment allocation cannot exceed open order
// quantity" is kept on the write and re-checked at dispatch; the open quantity of a size is its
// ordered quantity minus what the order's OTHER shipments pack, whatever their status. A
// shipment with no lines is a totals-only consignment and dispatches as before.
// Every command emits one outbox row (shp.shipment.changed.v1, carrying packLineCount) + one
// audit row (shp.shipment) in the same transaction.
public sealed class ShipmentService(IShipmentRepository shipments, IAuditWriter audit, IOutboxWriter outbox) : IShipmentApi
{
    public const string ShipmentChangedEvent = "shp.shipment.changed.v1";
    public const string PackListUpdateCommand = "shp.shipment.pack_list.update";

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
        await outbox.EnqueueAsync(ShipmentChangedEvent, ChangedEvent(shipment, packLineCount: 0), shipment.Id);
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
        var packLineCount = (await shipments.LinesForAsync(tenantId, shipment.Id, ct)).Length;

        await audit.WriteAsync("shp.shipment.update", "shp.shipment", shipment.Id, before,
            new { shipment.CustomerOrderId, shipment.FacilityId, shipment.Cartons, shipment.ShipmentDate, shipment.Carrier, shipment.ConsignmentNo });
        await outbox.EnqueueAsync(ShipmentChangedEvent, ChangedEvent(shipment, packLineCount), shipment.Id);
        await SaveAsync(ct);

        return ToDto(shipment);
    }

    // Dispatch: the decision — maker-checker-guarded (the creator cannot dispatch their own
    // shipment when the tenant flag is on), Draft-only, xmin-backstopped. NOT revision-guarded
    // (R-SHP-3). A shipment that carries a pack list must reconcile before the hand-over: the
    // lines account for exactly the consignment's cartons, and the allocation rule holds.
    public async Task<ShipmentDto> DispatchShipmentAsync(Guid tenantId, Guid shipmentId, string actor, CancellationToken ct = default)
    {
        var shipment = await shipments.FindTrackedAsync(tenantId, shipmentId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design

        if (await shipments.RequireMakerCheckerAsync(tenantId, ct) && shipment.CreatedBy == actor)
            throw new BusinessRuleProblem("MAKER_CHECKER_VIOLATION", "Maker-checker is on: the creator cannot dispatch this shipment.");

        var lines = await shipments.LinesForAsync(tenantId, shipment.Id, ct);
        if (lines.Length > 0)
        {
            // No lines = a totals-only consignment, legal as before (pilot behavior).
            var packedCartons = lines.Sum(l => (long)l.Cartons);
            if (packedCartons != shipment.Cartons)
                throw new BusinessRuleProblem("PACK_LIST_CARTON_MISMATCH",
                    $"The pack list accounts for {packedCartons} cartons but the consignment has {shipment.Cartons}. Make them match before dispatch.");

            // The allocation was checked when the list was saved; another shipment of the same
            // order may have taken the quantity since (or the rows predate the rule).
            var cells = await shipments.OrderCellsAsync(tenantId, shipment.CustomerOrderId, ct);
            var lineNo = cells.DistinctBy(c => c.OrderLineId).ToDictionary(c => c.OrderLineId, c => c.OrderLineNo);
            var ordered = cells.ToDictionary(c => (c.OrderLineId, c.ColorCode, c.SizeCode), c => c.OrderedQty);
            if (lines.Any(l => !ordered.ContainsKey((l.OrderLineId, l.ColorCode, l.SizeCode))))
                throw new BusinessRuleProblem("PACK_LINE_INVALID",
                    "The pack list names a size the order no longer carries. Correct the pack list before dispatch.");
            var over = await OverAllocatedAsync(tenantId, shipment,
                lines.Select(l => (Index: 0, l.OrderLineId, l.ColorCode, l.SizeCode, l.Qty)), ordered, lineNo, ct);
            if (over.Count > 0)
                throw new BusinessRuleProblem("SHIPMENT_OVER_ALLOCATION",
                    "Dispatch would take the order past its ordered quantity: "
                    + string.Join("; ", over.Select(Describe))
                    + ". Reduce the pack list before dispatch.");
        }

        var statusBefore = shipment.Status;
        var now = DateTime.UtcNow;
        shipment.Dispatch(actor, now); // InvalidStateProblem outside Draft

        await audit.WriteAsync("shp.shipment.dispatch", "shp.shipment", shipment.Id,
            new { status = statusBefore }, new { status = shipment.Status, shipment.DispatchedAtUtc });
        await outbox.EnqueueAsync(ShipmentChangedEvent, ChangedEvent(shipment, lines.Length), shipment.Id);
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
        var packLineCount = (await shipments.LinesForAsync(tenantId, shipment.Id, ct)).Length;

        await audit.WriteAsync("shp.shipment.deliver", "shp.shipment", shipment.Id,
            new { status = statusBefore }, new { status = shipment.Status, shipment.DeliveredAtUtc });
        await outbox.EnqueueAsync(ShipmentChangedEvent, ChangedEvent(shipment, packLineCount), shipment.Id);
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

    // ── Pack list ──

    // The read model (every status): the shipment's lines plus one option per ordered cell of its
    // customer order — what the editor offers, so the web needs no ord.* permission to build the form.
    public async Task<ShipmentPackListDto?> FindPackListAsync(Guid tenantId, Guid shipmentId, CancellationToken ct = default)
    {
        var shipment = await shipments.FindAsync(tenantId, shipmentId, ct);
        if (shipment is null) return null; // unknown or other tenant's id — indistinguishable by design
        return await PackListAsync(tenantId, shipment, await shipments.LinesForAsync(tenantId, shipmentId, ct), ct);
    }

    // Whole-list replace (the order-edit precedent): the request order is the line order, an empty
    // list clears it. Draft-only, revision-guarded like the field edit — and in the same order:
    // state before revision, so a stale page on a non-Draft shipment is 422, not 409.
    // Validation runs shape → duplicates → membership → allocation; the first gate that finds
    // something refuses the whole list, and nothing is written.
    public async Task<ShipmentPackListDto> UpdatePackListAsync(Guid tenantId, Guid shipmentId, string actor, ShipmentPackListUpdateRequest request, CancellationToken ct = default)
    {
        var shipment = await shipments.FindTrackedAsync(tenantId, shipmentId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design
        if (shipment.Status != "Draft")
            throw new InvalidStateProblem($"Shipment is {shipment.Status}; only Draft shipments can be edited.");
        if (shipment.Revision != request.ExpectedRevision)
            throw new RevisionConflictProblem("SHP_SHIPMENT_REVISION_CONFLICT");

        var inputs = request.Lines ?? [];

        // 1. Shape → 400 per field. A row that fails any field is left out of the later gates.
        var errors = new Dictionary<string, string[]>();
        var rows = new List<PackRow>();
        for (var i = 0; i < inputs.Length; i++)
        {
            var input = inputs[i];
            if (input is null)
            {
                errors[$"lines[{i}]"] = ["Pack line is required."];
                continue;
            }
            var color = input.ColorCode?.Trim();
            var size = input.SizeCode?.Trim();
            var shaped = true;
            if (input.OrderLineId == Guid.Empty)
            {
                errors[$"lines[{i}].orderLineId"] = ["Order line is required."];
                shaped = false;
            }
            if (string.IsNullOrEmpty(color))
            {
                errors[$"lines[{i}].colorCode"] = ["Color code is required."];
                shaped = false;
            }
            if (string.IsNullOrEmpty(size))
            {
                errors[$"lines[{i}].sizeCode"] = ["Size code is required."];
                shaped = false;
            }
            if (input.Cartons <= 0)
            {
                errors[$"lines[{i}].cartons"] = ["Cartons must be greater than zero."];
                shaped = false;
            }
            if (input.UnitsPerCarton <= 0)
            {
                errors[$"lines[{i}].unitsPerCarton"] = ["Units per carton must be greater than zero."];
                shaped = false;
            }
            if (shaped) rows.Add(new PackRow(i, input.OrderLineId, color!, size!, input.Cartons, input.UnitsPerCarton));
        }
        if (errors.Count > 0) throw new ValidationProblem(errors);

        // 2. The same (order line, color, size) twice → 422 on the later rows, the fields that
        //    make them the same size (the unique index is the backstop).
        var seen = new HashSet<(Guid, string, string)>();
        var duplicates = new Dictionary<string, string[]>();
        foreach (var row in rows)
        {
            if (seen.Add((row.OrderLineId, row.ColorCode, row.SizeCode))) continue;
            var message = $"({row.ColorCode}, {row.SizeCode}) is listed more than once for this order line.";
            duplicates[$"lines[{row.Index}].orderLineId"] = [message];
            duplicates[$"lines[{row.Index}].colorCode"] = [message];
            duplicates[$"lines[{row.Index}].sizeCode"] = [message];
        }
        if (duplicates.Count > 0)
            throw new RmgProblemException("PACK_LINE_DUPLICATE", "Duplicate pack line.", 422, duplicates);

        // 3. Membership → 422: every row must be a cell of THIS shipment's customer order. An
        //    unknown line, another order's line and another tenant's line are one answer — no
        //    existence leak — and so is a size the line does not carry.
        var cells = await shipments.OrderCellsAsync(tenantId, shipment.CustomerOrderId, ct);
        var cellsByLine = cells.ToLookup(c => c.OrderLineId);
        var lineNo = cells.DistinctBy(c => c.OrderLineId).ToDictionary(c => c.OrderLineId, c => c.OrderLineNo);
        var ordered = cells.ToDictionary(c => (c.OrderLineId, c.ColorCode, c.SizeCode), c => c.OrderedQty);
        var invalid = new Dictionary<string, string[]>();
        foreach (var row in rows)
        {
            var lineCells = cellsByLine[row.OrderLineId].ToArray();
            if (lineCells.Length == 0)
            {
                invalid[$"lines[{row.Index}].orderLineId"] = ["This order line is not on the shipment's customer order."];
                continue;
            }
            if (!lineCells.Any(c => c.ColorCode == row.ColorCode))
            {
                invalid[$"lines[{row.Index}].colorCode"] = [$"({row.ColorCode}) is not a color of this order line."];
                continue;
            }
            if (!lineCells.Any(c => c.ColorCode == row.ColorCode && c.SizeCode == row.SizeCode))
                invalid[$"lines[{row.Index}].sizeCode"] = [$"({row.ColorCode}, {row.SizeCode}) is not ordered on this order line."];
        }
        if (invalid.Count > 0)
            throw new RmgProblemException("PACK_LINE_INVALID", "Pack line is not on this shipment's order.", 422, invalid);

        // 4. Open quantity → 422 on the two fields that form the quantity.
        var over = await OverAllocatedAsync(tenantId, shipment,
            rows.Select(r => (r.Index, r.OrderLineId, r.ColorCode, r.SizeCode, (decimal)r.Cartons * r.UnitsPerCarton)),
            ordered, lineNo, ct);
        if (over.Count > 0)
        {
            var allocationErrors = new Dictionary<string, string[]>();
            foreach (var row in over)
            {
                var message = Describe(row) + ".";
                allocationErrors[$"lines[{row.Index}].cartons"] = [message];
                allocationErrors[$"lines[{row.Index}].unitsPerCarton"] = [message];
            }
            throw new RmgProblemException("SHIPMENT_OVER_ALLOCATION", "Shipment allocation cannot exceed open order quantity.", 422, allocationErrors);
        }

        // Persist: the whole list swaps in one change set with audit + outbox; the shipment's own
        // row is touched (revision bump), so the next write is guarded on this one.
        var before = await shipments.LinesForAsync(tenantId, shipment.Id, ct);
        var now = DateTime.UtcNow;
        var lines = rows.Select((row, i) => new ShipmentLine
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ShipmentId = shipment.Id,
            LineNo = i + 1,
            OrderLineId = row.OrderLineId,
            ColorCode = row.ColorCode,
            SizeCode = row.SizeCode,
            Cartons = row.Cartons,
            UnitsPerCarton = row.UnitsPerCarton,
            Qty = (decimal)row.Cartons * row.UnitsPerCarton, // derived at the write, never client-set
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = actor,
        }).ToArray();

        shipment.ReplacePackList(actor, now); // InvalidStateProblem outside Draft; bumps the revision
        await shipments.ReplaceLinesAsync(tenantId, shipment.Id, lines, ct);
        await audit.WriteAsync(PackListUpdateCommand, "shp.shipment", shipment.Id,
            new { lines = before.Select(AuditLine).ToArray() }, // before/after = the line sets
            new { lines = lines.Select(AuditLine).ToArray() });
        await outbox.EnqueueAsync(ShipmentChangedEvent, ChangedEvent(shipment, lines.Length), shipment.Id);
        await SaveAsync(ct);

        return await PackListAsync(tenantId, shipment, lines, ct);
    }

    // The shared read model: lines in line order, then one option per ordered cell ordered by
    // line, color and size (ordinal — stable whatever the database collation).
    private async Task<ShipmentPackListDto> PackListAsync(Guid tenantId, Rmg.Modules.Shipment.Domain.Shipment shipment,
        ShipmentLine[] lines, CancellationToken ct)
    {
        var cells = await shipments.OrderCellsAsync(tenantId, shipment.CustomerOrderId, ct);
        var others = await shipments.PackedOnOtherShipmentsAsync(tenantId, shipment.CustomerOrderId, shipment.Id, ct);
        var allocatedByCell = others.ToDictionary(p => (p.OrderLineId, p.ColorCode, p.SizeCode), p => p.Qty);

        var options = cells
            .OrderBy(c => c.OrderLineNo)
            .ThenBy(c => c.ColorCode, StringComparer.Ordinal)
            .ThenBy(c => c.SizeCode, StringComparer.Ordinal)
            .Select(c =>
            {
                var allocated = allocatedByCell.GetValueOrDefault((c.OrderLineId, c.ColorCode, c.SizeCode));
                return new ShipmentPackOptionDto(c.OrderLineId, c.OrderLineNo, c.StyleCode, c.ColorCode, c.SizeCode,
                    ToInt(c.OrderedQty), ToInt(allocated), ToInt(c.OrderedQty - allocated));
            })
            .ToArray();

        return new ShipmentPackListDto(shipment.Id, shipment.Revision, shipment.Status,
            lines.Select(l => new ShipmentLineDto(l.Id, l.LineNo, l.OrderLineId, l.ColorCode, l.SizeCode,
                l.Cartons, l.UnitsPerCarton, ToInt(l.Qty))).ToArray(),
            options);
    }

    // The invariant (spec SHP-0161/0162): a packed quantity plus what the order's OTHER shipments
    // pack must not exceed the ordered size quantity. The shipment under check never counts
    // against itself — replacing 10 by 20 passes while the order has room. `packed` carries each
    // row's request index, which the write turns into its field key; dispatch sends 0, because its
    // answer has no request fields to point at.
    private async Task<List<OverAllocation>> OverAllocatedAsync(Guid tenantId, Rmg.Modules.Shipment.Domain.Shipment shipment,
        IEnumerable<(int Index, Guid OrderLineId, string ColorCode, string SizeCode, decimal Qty)> packed,
        Dictionary<(Guid OrderLineId, string ColorCode, string SizeCode), decimal> ordered, IReadOnlyDictionary<Guid, int> lineNo,
        CancellationToken ct)
    {
        var others = await shipments.PackedOnOtherShipmentsAsync(tenantId, shipment.CustomerOrderId, shipment.Id, ct);
        var allocated = others.ToDictionary(p => (p.OrderLineId, p.ColorCode, p.SizeCode), p => p.Qty);
        var over = new List<OverAllocation>();
        foreach (var (index, orderLineId, colorCode, sizeCode, qty) in packed)
        {
            var orderedQty = ordered[(orderLineId, colorCode, sizeCode)];
            var allocatedQty = allocated.GetValueOrDefault((orderLineId, colorCode, sizeCode));
            if (qty + allocatedQty > orderedQty)
                over.Add(new OverAllocation(index, lineNo[orderLineId], colorCode, sizeCode, qty, orderedQty, allocatedQty));
        }
        return over;
    }

    // One offending row in words (no closing period — callers end the sentence).
    private static string Describe(OverAllocation row) =>
        $"order line {row.LineNo} ({row.ColorCode}, {row.SizeCode}): {row.Qty} packed here, "
        + $"but only {row.OrderedQty - row.AllocatedQty} of {row.OrderedQty} ordered is still open "
        + $"({row.AllocatedQty} on other shipments)";

    private static ShipmentDto ToDto(Rmg.Modules.Shipment.Domain.Shipment shipment) =>
        new(shipment.Id, shipment.Code, shipment.CustomerOrderId, shipment.FacilityId, shipment.Cartons,
            shipment.ShipmentDate, shipment.Carrier, shipment.ConsignmentNo, shipment.Status,
            shipment.Revision, shipment.DispatchedAtUtc, shipment.DeliveredAtUtc);

    // The one event every command emits; packLineCount rides on all of them so a consumer never
    // has to treat it as optional (the costing/order lineCount precedent).
    private static object ChangedEvent(Rmg.Modules.Shipment.Domain.Shipment shipment, int packLineCount) =>
        new { shipmentId = shipment.Id, code = shipment.Code, status = shipment.Status, packLineCount };

    // camelCase on purpose: the audit diff serializes with default options, and these are the
    // API's own field names.
    private static object AuditLine(ShipmentLine line) =>
        new { lineNo = line.LineNo, orderLineId = line.OrderLineId, colorCode = line.ColorCode, sizeCode = line.SizeCode,
            cartons = line.Cartons, unitsPerCarton = line.UnitsPerCarton, qty = line.Qty };

    // The wire model speaks int; numeric(18,0) could in principle exceed it — saturate rather than overflow.
    private static int ToInt(decimal value) => value >= int.MaxValue ? int.MaxValue : (int)value;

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
