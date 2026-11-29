/**
 * Client mirror of the order-capture server rules: header completeness, per-line
 * version/price/qty>0, variant-matrix cell membership, schedule pairs. The rules
 * live here (pure, vitest-covered); the copy comes from the caller's dict.
 */

export type OrderHeaderInput = {
  code: string;
  buyerId: string;
  buyerPo: string;
  currency: string;
  orderDate: string;
};

export type OrderLineInput = {
  styleVersionId: string;
  price: string;
  /** `${color}|${size}` -> qty text */
  qtys: Record<string, string>;
  schedules: { shipDate: string; qty: string }[];
};

export type OrderVersionRef = { id: string; cells: string[] };

export type OrderProblemMsgs = {
  code: string;
  buyer: string;
  buyerPo: string;
  currency: string;
  orderDate: string;
  version: string;
  price: string;
  noQty: string;
  qtyPositive: string;
  cellMismatch: string;
  scheduleHalf: string;
};

export function orderProblems(
  header: OrderHeaderInput,
  lines: OrderLineInput[],
  versions: OrderVersionRef[],
  msgs: OrderProblemMsgs,
): { scope: string; msg: string }[] {
  const problems: { scope: string; msg: string }[] = [];
  if (!header.code.trim()) problems.push({ scope: "code", msg: msgs.code });
  if (!header.buyerId) problems.push({ scope: "buyerId", msg: msgs.buyer });
  if (!header.buyerPo.trim()) problems.push({ scope: "buyerPo", msg: msgs.buyerPo });
  if (header.currency.trim().length !== 3) problems.push({ scope: "currency", msg: msgs.currency });
  if (!header.orderDate) problems.push({ scope: "orderDate", msg: msgs.orderDate });
  lines.forEach((line, i) => {
    const option = versions.find((v) => v.id === line.styleVersionId);
    if (!option) {
      problems.push({ scope: `line${i}`, msg: msgs.version });
      return;
    }
    const price = Number(line.price);
    if (line.price === "" || Number.isNaN(price) || price < 0) {
      problems.push({ scope: `line${i}`, msg: msgs.price });
    }
    const filled = Object.entries(line.qtys).filter(([, v]) => v !== "");
    if (filled.length === 0) {
      problems.push({ scope: `line${i}`, msg: msgs.noQty });
    }
    for (const [cell, value] of filled) {
      const qty = Number(value);
      if (!option.cells.includes(cell)) {
        problems.push({ scope: `line${i}`, msg: `${cell.split("|").join(" / ")} — ${msgs.cellMismatch}` });
      } else if (Number.isNaN(qty) || qty <= 0) {
        problems.push({ scope: `line${i}`, msg: `${cell.split("|").join(" / ")} — ${msgs.qtyPositive}` });
      }
    }
    line.schedules.forEach((schedule) => {
      if ((schedule.shipDate === "") !== (schedule.qty === "")) {
        problems.push({ scope: `line${i}`, msg: msgs.scheduleHalf });
      }
    });
  });
  return problems;
}
