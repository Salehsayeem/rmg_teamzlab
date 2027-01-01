namespace Rmg.Modules.Shipment.Contracts;

// SHP shipment endpoint payloads; success responses are Envelope-wrapped by the controller (R-1).
public sealed record ShipmentCreateRequest(string? Code, Guid CustomerOrderId, Guid? FacilityId, int Cartons, DateOnly ShipmentDate, string? Carrier, string? ConsignmentNo);

// Update payload — the code is immutable post-create (ruled), so the body omits it;
// expectedRevision carries the optimistic-concurrency guard (409 on mismatch).
public sealed record ShipmentUpdateRequest(Guid CustomerOrderId, Guid? FacilityId, int Cartons, DateOnly ShipmentDate, string? Carrier, string? ConsignmentNo, int ExpectedRevision);

// Read contract — the status and lifecycle timestamps are server-stamped, never echoed from a client.
public sealed record ShipmentDto(Guid Id, string Code, Guid CustomerOrderId, Guid? FacilityId, int Cartons, DateOnly ShipmentDate, string? Carrier, string? ConsignmentNo, string Status, int Revision, DateTime? DispatchedAtUtc, DateTime? DeliveredAtUtc);

// Pack list (plan ruling R-SHP-1, 2026-12-31): the replace payload — the whole list, the request
// order being the line order; an empty Lines array clears it. Color/size are nullable so a blank
// one lands as a 400 per-field error from the service, never a bare binding failure.
public sealed record ShipmentPackLineInput(Guid OrderLineId, string? ColorCode, string? SizeCode, int Cartons, int UnitsPerCarton);

public sealed record ShipmentPackListUpdateRequest(int ExpectedRevision, ShipmentPackLineInput[]? Lines);

// Pack list read contract — qty and every option quantity are server-derived, never echoed.
public sealed record ShipmentLineDto(Guid Id, int LineNo, Guid OrderLineId, string ColorCode, string SizeCode, int Cartons, int UnitsPerCarton, int Qty);

// One ordered size of the shipment's customer order — what the editor offers, so the web needs no
// ord.* permission to build the form. AllocatedQty is what the order's OTHER shipments pack;
// RemainingQty = OrderedQty − AllocatedQty.
public sealed record ShipmentPackOptionDto(Guid OrderLineId, int OrderLineNo, string StyleCode, string ColorCode, string SizeCode, int OrderedQty, int AllocatedQty, int RemainingQty);

public sealed record ShipmentPackListDto(Guid ShipmentId, int Revision, string Status, ShipmentLineDto[] Lines, ShipmentPackOptionDto[] Options);
