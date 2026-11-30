/**
 * CST cost-sheet read + write models, mirroring the API contracts
 * (src/Modules/Costing/Contracts/CostingDtos.cs) — camelCase as serialized.
 * Types only, so both server components and the "use server" actions module can
 * import them (actions may only export functions).
 */

export type CostHead = "Material" | "Labor" | "Other";

/** One line of a sheet; Amount is server-derived ((qty ?? samMinutes) × rate), never echoed. */
export type CostLineDto = {
  id: string;
  lineNo: number;
  costHead: CostHead | string;
  materialId: string | null;
  description: string | null;
  samMinutes: number | null;
  qty: number | null;
  uomCode: string | null;
  rate: number;
  amount: number;
};

export type CostTotalsDto = {
  directCost: number;
  overheadAmount: number;
  commissionAmount: number;
  totalCost: number;
  quotedPrice: number;
  marginAmount: number;
  /** Null when the quote is zero — a percentage of zero is undefined, not 0. */
  marginPct: number | null;
};

export type CostSheetDto = {
  id: string;
  code: string;
  styleVersionId: string;
  currency: string;
  quotedPrice: number;
  overheadPct: number;
  commissionPct: number;
  status: "Draft" | "Submitted" | "Approved" | string;
  revision: number;
  lines: CostLineDto[];
  totals: CostTotalsDto;
};

export type CostLineInput = {
  costHead: CostHead;
  materialId: string | null;
  description: string | null;
  samMinutes: number | null;
  qty: number | null;
  uomCode: string | null;
  rate: number;
};

export type CostSheetCreateRequest = {
  code: string;
  styleVersionId: string;
  currency: string;
  quotedPrice: number;
  overheadPct: number;
  commissionPct: number;
  lines: CostLineInput[];
};

/**
 * Client mirror of the server totals (CostingMath.Compute, plan R-CST-5):
 * direct = Σ line amounts; overhead and commission apply to the direct cost;
 * total = direct + overhead + commission; margin = quoted − total; marginPct is
 * null when the quote is zero. No rounding — the server's precision contract.
 */
export function costingTotals(
  amounts: number[],
  overheadPct: number,
  commissionPct: number,
  quotedPrice: number,
): CostTotalsDto {
  const directCost = amounts.reduce((sum, amount) => sum + amount, 0);
  const overheadAmount = (directCost * overheadPct) / 100;
  const commissionAmount = (directCost * commissionPct) / 100;
  const totalCost = directCost + overheadAmount + commissionAmount;
  const marginAmount = quotedPrice - totalCost;
  return {
    directCost,
    overheadAmount,
    commissionAmount,
    totalCost,
    quotedPrice,
    marginAmount,
    // Server rule (CostingMath, R-CST-5): marginPct exists only for a positive quote.
    marginPct: quotedPrice > 0 ? (marginAmount / quotedPrice) * 100 : null,
  };
}

/**
 * Display formatting (loop ruling 2026-11-30): raw floats read like corruption
 * ("1.6099999999999999", "22.89923076923077%") and the spec pins explicit
 * currency. Sheet-level money groups at 2 dp ("USD 6.50" — the dashboard's
 * convention); quantities and line amounts keep up to 4 dp with trailing zeros
 * trimmed (1.512 is a real consumption × rate value); percentages at 2 dp.
 */
export function formatMoney(amount: number, currency?: string): string {
  const grouped = amount.toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  return currency ? `${currency} ${grouped}` : grouped;
}

export function formatQty(value: number): string {
  return Number(value.toFixed(4)).toString();
}

export function formatPct(value: number): string {
  return value.toFixed(2);
}
