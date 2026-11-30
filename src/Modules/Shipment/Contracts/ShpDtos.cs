namespace Rmg.Modules.Shipment.Contracts;

// SHP shipment endpoint payloads; success responses are Envelope-wrapped by the controller (R-1).
public sealed record ShipmentCreateRequest(string? Code, Guid CustomerOrderId, Guid? FacilityId, int Cartons, DateOnly ShipmentDate, string? Carrier, string? ConsignmentNo);

// Read contract — the status and lifecycle timestamps are server-stamped, never echoed from a client.
public sealed record ShipmentDto(Guid Id, string Code, Guid CustomerOrderId, Guid? FacilityId, int Cartons, DateOnly ShipmentDate, string? Carrier, string? ConsignmentNo, string Status, int Revision, DateTime? DispatchedAtUtc, DateTime? DeliveredAtUtc);
