/**
 * Client mirror of the pack-list rules the shipment editor checks before a save
 * (pure, vitest-covered — the orderValidation pattern). The server stays the
 * validator for everything that depends on live data (the open quantity); these
 * rules only catch what is wrong by construction, so a save never leaves the
 * screen with a row the API would have to refuse.
 */

export type PackOptionRef = { orderLineId: string; colorCode: string; sizeCode: string };

export type PackRow = {
  /** The chosen size as packKey(...); "" until one is picked. */
  key: string;
  cartons: string;
  unitsPerCarton: string;
};

export type PackProblemMsgs = { option: string; duplicate: string; cartons: string; units: string };

export type PackProblem = { scope: string; field: "option" | "cartons" | "units"; msg: string };

export type PackPayloadRow = {
  orderLineId: string;
  colorCode: string;
  sizeCode: string;
  cartons: number;
  unitsPerCarton: number;
};

/** The largest value the API's `int` columns take. */
const INT_MAX = 2147483647;

/** One ordered size, identified by order line, color and size together. */
export function packKey(option: PackOptionRef): string {
  return `${option.orderLineId}|${option.colorCode}|${option.sizeCode}`;
}

/** A positive whole number the API accepts for an int column; null for anything else. */
export function wholePositive(text: string): number | null {
  const trimmed = text.trim();
  if (!/^\d+$/.test(trimmed)) return null;
  const value = Number(trimmed);
  return value > 0 && value <= INT_MAX ? value : null;
}

/**
 * Units on a row — cartons × units per carton — or null while either field is not a
 * valid number, or when the product is too large to be shown exactly.
 */
export function rowQty(row: PackRow): number | null {
  const cartons = wholePositive(row.cartons);
  const units = wholePositive(row.unitsPerCarton);
  if (cartons === null || units === null) return null;
  const qty = cartons * units;
  return Number.isSafeInteger(qty) ? qty : null;
}

/** A row with nothing entered in it. It carries no value, so it is never sent and never a problem. */
export function isBlankRow(row: PackRow): boolean {
  return row.key === "" && row.cartons.trim() === "" && row.unitsPerCarton.trim() === "";
}

/** Cartons entered so far across the rows; a field that is not a valid number counts as zero. */
export function totalCartons(rows: PackRow[]): number {
  return rows.reduce((sum, row) => sum + (wholePositive(row.cartons) ?? 0), 0);
}

/** Units entered so far across the rows; a row without an exact quantity contributes nothing. */
export function totalUnits(rows: PackRow[]): number {
  return rows.reduce((sum, row) => sum + (rowQty(row) ?? 0), 0);
}

/**
 * Shape problems by row scope (`row${i}`) and field. Blank rows are skipped: they
 * are left out of the payload, so there is nothing to correct. A size picked twice
 * is flagged on the later row only — the earlier one is the row that stands.
 */
export function packProblems(rows: PackRow[], options: PackOptionRef[], msgs: PackProblemMsgs): PackProblem[] {
  const offered = new Set(options.map(packKey));
  const seen = new Set<string>();
  const problems: PackProblem[] = [];
  rows.forEach((row, i) => {
    if (isBlankRow(row)) return;
    const scope = `row${i}`;
    if (row.key === "" || !offered.has(row.key)) {
      problems.push({ scope, field: "option", msg: msgs.option });
      return;
    }
    // Set.add returns the set itself, so membership is asked before the key is recorded.
    if (seen.has(row.key)) {
      problems.push({ scope, field: "option", msg: msgs.duplicate });
      return;
    }
    seen.add(row.key);
    if (wholePositive(row.cartons) === null) problems.push({ scope, field: "cartons", msg: msgs.cartons });
    if (wholePositive(row.unitsPerCarton) === null) problems.push({ scope, field: "units", msg: msgs.units });
  });
  return problems;
}

/**
 * The wire rows in display order. Blank rows are left out, so an all-blank editor sends `[]` — a clear.
 * A row's order line, color and size are read from the option its key was built from: the key
 * identifies a choice, it is never taken apart again (a code may hold the separator).
 */
export function packPayload(rows: PackRow[], options: PackOptionRef[]): PackPayloadRow[] {
  return rows.flatMap((row) => {
    if (isBlankRow(row)) return [];
    const option = options.find((candidate) => packKey(candidate) === row.key);
    return [
      {
        orderLineId: option?.orderLineId ?? "",
        colorCode: option?.colorCode ?? "",
        sizeCode: option?.sizeCode ?? "",
        cartons: wholePositive(row.cartons) ?? 0,
        unitsPerCarton: wholePositive(row.unitsPerCarton) ?? 0,
      },
    ];
  });
}

/**
 * For each displayed row, its index in the payload (null = blank, not sent). The
 * API keys a row's field errors by payload position (`lines[j].cartons`); this is
 * how such an error finds the row it belongs to.
 */
export function payloadIndexes(rows: PackRow[]): (number | null)[] {
  let next = 0;
  return rows.map((row) => (isBlankRow(row) ? null : next++));
}
