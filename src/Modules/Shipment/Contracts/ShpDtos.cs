namespace Rmg.Modules.Shipment.Contracts;

// SHP shipment endpoint payloads; success responses are Envelope-wrapped by the controller (R-1).
public sealed record ShipmentCreateRequest(string? Code, Guid CustomerOrderId, Guid? FacilityId, int Cartons, DateOnly ShipmentDate, string? Carrier, string? ConsignmentNo);

// Update payload — the code is immutable post-create (ruled), so the body omits it;
// expectedRevision carries the optimistic-concurrency guard (409 on mismatch).
public sealed record ShipmentUpdateRequest(Guid CustomerOrderId, Guid? FacilityId, int Cartons, DateOnly ShipmentDate, string? Carrier, string? ConsignmentNo, int ExpectedRevision);

// Read contract — the status and lifecycle timestamps are server-stamped, never echoed from a client.
public sealed record ShipmentDto(Guid Id, string Code, Guid CustomerOrderId, Guid? FacilityId, int Cartons, DateOnly ShipmentDate, string? Carrier, string? ConsignmentNo, string Status, int Revision, DateTime? DispatchedAtUtc, DateTime? DeliveredAtUtc);
