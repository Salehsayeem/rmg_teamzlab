/**
 * ENG production-order read + write models, mirroring the API contracts
 * (src/Modules/Production/Contracts/EngDtos.cs) — camelCase as serialized.
 * Types and pure helpers only, so server components, the "use server" actions
 * module and vitest can all import it.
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

/** One material line of an order's BOM — captured by the release, or previewed while Draft. */
export type ProductionBomLineDto = {
  lineNo: number;
  materialId: string;
  /** Material code and name, resolved server-side (the client never joins pdm). */
  materialCode: string;
  materialName: string;
  uomCode: string;
  qtyPerUnit: number;
  wastePct: number;
  /** qtyPerUnit × the order's plannedQty × (1 + wastePct / 100), computed by the server. */
  requiredQty: number;
};

/**
 * GET /eng/production-orders/{id}/bom. `source` says where the lines come from:
 * - "Snapshot" — a Released order: the lines the release captured, frozen with it.
 * - "Preview" — a Draft order: the style version's current released BOM at the planned quantity.
 * - "None" — no lines: the version has no released BOM (Draft), or the release predates snapshots (Released).
 */
export type ProductionBomDto = {
  productionOrderId: string;
  orderStatus: "Draft" | "Released" | string;
  source: "Snapshot" | "Preview" | "None" | string;
  plannedQty: number;
  lines: ProductionBomLineDto[];
};

/**
 * Required-quantity totals per UOM, in the order the UOMs first appear on the list.
 * Kilograms and pieces never add up: a list with mixed UOMs gets one figure per
 * UOM, a single-UOM list the one sum — so no total is ever a meaningless number.
 */
export function requiredTotalsByUom(
  lines: readonly { uomCode: string; requiredQty: number }[],
): { uomCode: string; requiredQty: number }[] {
  const totals: { uomCode: string; requiredQty: number }[] = [];
  for (const line of lines) {
    const existing = totals.find((total) => total.uomCode === line.uomCode);
    if (existing) existing.requiredQty += line.requiredQty;
    else totals.push({ uomCode: line.uomCode, requiredQty: line.requiredQty });
  }
  return totals;
}
