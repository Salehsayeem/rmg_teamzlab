namespace Rmg.Modules.Production.Contracts;

// ENG production-order endpoint payloads; success responses are Envelope-wrapped by the controller (R-1).
public sealed record ProductionOrderCreateRequest(string? Code, Guid StyleVersionId, Guid? FacilityId, decimal PlannedQty, DateOnly OrderDate, DateOnly DueDate);

// Draft-only field edit; code immutable identity, release timestamp stays server-stamped.
public sealed record ProductionOrderUpdateRequest(Guid StyleVersionId, Guid? FacilityId, decimal PlannedQty, DateOnly OrderDate, DateOnly DueDate, int ExpectedRevision);

// Read contract — the status and release timestamp are server-stamped, never echoed from a client.
public sealed record ProductionOrderDto(Guid Id, string Code, Guid StyleVersionId, Guid? FacilityId, decimal PlannedQty, DateOnly OrderDate, DateOnly DueDate, string Status, int Revision, DateTime? ReleasedAtUtc);

// One material line of an order's BOM. RequiredQty is what the whole order needs:
// QtyPerUnit × PlannedQty × (1 + WastePct / 100). Material code and name arrive resolved from pdm —
// the client never joins.
public sealed record ProductionBomLineDto(int LineNo, Guid MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal QtyPerUnit, decimal WastePct, decimal RequiredQty);

// Material list of an order (GET /eng/production-orders/{id}/bom). Source says where the lines come from:
// "Snapshot" — a Released order's captured lines, frozen with the release; "Preview" — a Draft order's
// view of the version's current Released BOM at the planned quantity, i.e. what release will capture;
// "None" — no lines: a Draft order whose version has no Released BOM, or a Released order that was
// released before snapshots existed.
public sealed record ProductionBomDto(Guid ProductionOrderId, string OrderStatus, string Source, decimal PlannedQty, ProductionBomLineDto[] Lines);
