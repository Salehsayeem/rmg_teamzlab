/**
 * SMP sampling-round read + write models, mirroring the API contracts
 * (src/Modules/Sampling/Contracts/SmpDtos.cs) — camelCase as serialized.
 */

export type SamplingRoundDto = {
  id: string;
  code: string;
  styleVersionId: string;
  roundType: string;
  status: "Draft" | "Sent" | "Approved" | "Rejected" | string;
  revision: number;
  requestedAtUtc: string;
  sentAtUtc: string | null;
  decisionAtUtc: string | null;
  notes: string | null;
  rejectReason: string | null;
};

export type SamplingRoundCreateRequest = {
  code?: string | null;
  styleVersionId: string;
  roundType?: string | null;
  notes?: string | null;
};

export type SamplingRoundRejectRequest = {
  reason: string;
};

/** Mirror of the service's RoundTypes array (SamplingService.cs). */
export const ROUND_TYPES = ["Proto", "Fit", "SizeSet", "PreProduction", "Shipment"] as const;
