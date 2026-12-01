/**
 * ENG production-order read + write models, mirroring the API contracts
 * (src/Modules/Production/Contracts/EngDtos.cs) — camelCase as serialized.
 */

export type ProductionOrderDto = {
  id: string;
  code: string;
  styleVersionId: string;
  facilityId: string | null;
  plannedQty: number;
  orderDate: string;
  dueDate: string;
  status: "Draft" | "Released" | string;
  revision: number;
  releasedAtUtc: string | null;
};

export type ProductionOrderCreateRequest = {
  code?: string | null;
  styleVersionId: string;
  facilityId?: string | null;
  plannedQty: number;
  orderDate: string;
  dueDate: string;
};
