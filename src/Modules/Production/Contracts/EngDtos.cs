namespace Rmg.Modules.Production.Contracts;

// ENG production-order endpoint payloads; success responses are Envelope-wrapped by the controller (R-1).
public sealed record ProductionOrderCreateRequest(string? Code, Guid StyleVersionId, Guid? FacilityId, decimal PlannedQty, DateOnly OrderDate, DateOnly DueDate);

// Draft-only field edit; code immutable identity, release timestamp stays server-stamped.
public sealed record ProductionOrderUpdateRequest(Guid StyleVersionId, Guid? FacilityId, decimal PlannedQty, DateOnly OrderDate, DateOnly DueDate, int ExpectedRevision);

// Read contract — the status and release timestamp are server-stamped, never echoed from a client.
public sealed record ProductionOrderDto(Guid Id, string Code, Guid StyleVersionId, Guid? FacilityId, decimal PlannedQty, DateOnly OrderDate, DateOnly DueDate, string Status, int Revision, DateTime? ReleasedAtUtc);
