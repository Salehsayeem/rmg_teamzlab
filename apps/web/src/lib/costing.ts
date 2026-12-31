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

/** Line values (qty, SAM minutes, rate, amount) are stored at numeric(18,4). */
const LINE_DP = 4;
/** A 4-dp line amount under a 2-dp percentage carries up to 6 decimals — the precision
 *  of overhead, commission, total and margin. */
const TOTAL_DP = 6;

/**
 * A value snapped onto `maxDigits` decimals (IEEE negative zero dropped). Rounding
 * FIRST is what lets the trimmed formatters print a zero that rounded to zero as a
 * plain zero — never "-0", which read like corruption next to a rejected quote.
 */
function snapped(value: number, maxDigits: number): number {
  return Number(value.toFixed(maxDigits)) + 0;
}

function grouped(amount: number, currency: string | undefined, min: number, max: number): string {
  const text = amount.toLocaleString("en-US", { minimumFractionDigits: min, maximumFractionDigits: max });
  return currency ? `${currency} ${text}` : text;
}

/**
 * Display formatting (loop ruling 2026-11-30): raw floats read like corruption
 * ("1.6099999999999999", "22.89923076923077%") and the spec pins explicit
 * currency. Sheet-level money — the quoted price, list cells — groups at 2 dp
 * ("USD 6.50", the dashboard's convention); percentages at 2 dp.
 */
export function formatMoney(amount: number, currency?: string): string {
  // Only the SIGN of a rounded-to-zero value is touched (a margin of −0.00155 printed
  // "USD -0.00"); the 2-dp rounding itself stays the formatter's, as it always was.
  return grouped(snapped(amount, 2) === 0 ? 0 : amount, currency, 2, 2);
}

/**
 * Line rate and amount at their STORED precision: up to 4 dp, trailing zeros trimmed
 * ("USD 1.512", "4.5"). A consumption × rate value is real costing data — rounding it
 * to 2 dp reported "USD 0.06" for a line that costs 0.063.
 */
export function formatLineMoney(amount: number, currency?: string): string {
  return grouped(snapped(amount, LINE_DP), currency, 0, LINE_DP);
}

/**
 * Computed totals (direct cost, overhead, commission, total, margin) — exact, with
 * trailing zeros trimmed ("USD 5.01155"). Approve compares EXACT decimals (quoted ≥
 * total): a total of 5.01155 shown as "USD 5.01" sat next to a rejected quote of 5.01.
 */
export function formatTotalMoney(amount: number, currency?: string): string {
  return grouped(snapped(amount, TOTAL_DP), currency, 0, TOTAL_DP);
}

/**
 * A line's amount as the server stores it: the product lands on numeric(18,4) before
 * the totals are computed from it. The form's live preview goes through the same snap,
 * so it shows the numbers the saved sheet will show.
 */
export function lineAmount(qty: number, rate: number): number {
  return snapped(qty * rate, LINE_DP);
}

export function formatQty(value: number): string {
  return String(snapped(value, LINE_DP));
}

export function formatPct(value: number): string {
  // Same discipline as formatMoney: the sign of a zero goes, the rounding stays.
  return (snapped(value, 2) === 0 ? 0 : value).toFixed(2);
}
