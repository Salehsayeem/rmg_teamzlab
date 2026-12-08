namespace Rmg.Modules.Sampling.Contracts;

// SMP sampling-round endpoint payloads; success responses are Envelope-wrapped by the controller (R-1).
public sealed record SamplingRoundCreateRequest(string? Code, Guid StyleVersionId, string? RoundType, string? Notes);

// Draft-only field edit; code immutable identity, decision timestamps stay server-stamped.
public sealed record SamplingRoundUpdateRequest(Guid StyleVersionId, string? RoundType, string? Notes, int ExpectedRevision);

public sealed record SamplingRoundRejectRequest(string? Reason);

// Read contract — the decision timestamps and status are server-stamped, never echoed from a client.
public sealed record SamplingRoundDto(Guid Id, string Code, Guid StyleVersionId, string RoundType, string Status, int Revision, DateTime RequestedAtUtc, DateTime? SentAtUtc, DateTime? DecisionAtUtc, string? Notes, string? RejectReason);
