import { expect, test, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { apiGet, envelope, pickCombobox, STATE_FILE } from "./harness";

/**
 * Shipment pack list through the UI (plan ruling R-SHP-1), on the journey's order
 * ORD-E2E-01 (flow.spec.ts leaves it Confirmed: RED/S, RED/M, BLUE/S and BLUE/M at
 * 100 each). Runs after flow.spec.ts (alphabetical, workers: 1) and rides the admin
 * storage state its single UI login wrote — admin holds edit and dispatch, and the
 * demo tenant's maker-checker is off, so one user may both pack and dispatch.
 *
 * Serial by design: each step feeds the next (the consignment created in step 1).
 *   1. create a consignment for the order through the shipment form
 *   2. add pack rows, save, read the table and its totals (editor axe-checked)
 *   3. force an over-allocation: the error lands on its fields, every value survives
 *   4. dispatch is refused while the list disagrees with the carton count, then
 *      succeeds once the consignment is aligned; the list turns read-only
 */

/** The pack list card of the shipment detail page. */
const packList = (page: Page) => page.getByRole("region", { name: "Pack list" });
const row = (page: Page, n: number) => ({
  size: page.getByRole("combobox", { name: `Row ${n} line and size`, exact: true }),
  cartons: page.getByLabel(`Row ${n} cartons`, { exact: true }),
  units: page.getByLabel(`Row ${n} units per carton`, { exact: true }),
});

async function expectNoSeriousViolations(page: Page): Promise<void> {
  const results = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa"]).analyze();
  expect(
    results.violations
      .filter((v) => v.impact === "serious" || v.impact === "critical")
      .map((v) => `${v.id} (${v.impact}) ×${v.nodes.length}`),
  ).toEqual([]);
}

test.describe.serial("shipment pack list", () => {
  test.use({ storageState: STATE_FILE });

  let shipmentId = "";
  const code = `SHP-E2E-PK-${Date.now()}`;

  test("create a consignment for the journey's order through the shipment form", async ({ page }) => {
    await page.goto("/en/shipment/new");
    await page.getByRole("status").waitFor({ state: "hidden" });
    await page.locator("#shipment-code").fill(code);
    await pickCombobox(page.getByLabel("Confirmed customer order"), "ORD-E2E-01");
    await page.getByLabel("Cartons").fill("10");
    await page.getByLabel("Ship date").fill("2026-12-20");
    await page.getByRole("button", { name: "Create shipment" }).click();

    await page.waitForURL(/\/en\/shipment\/[0-9a-f-]{36}$/);
    shipmentId = new URL(page.url()).pathname.split("/").pop() ?? "";
    await expect(page.getByRole("status")).toBeHidden();
    // A fresh consignment has no pack list: the empty state says the list is optional,
    // and the admin (shp.shipment.edit) is offered the way in.
    const card = packList(page);
    await expect(card.getByText("No pack list")).toBeVisible();
    await expect(card.getByText("A pack list is optional; without one this consignment records only its carton count.")).toBeVisible();
  });

  test("pack rows save, and the read table lists them with totals (editor axe-checked)", async ({ page }) => {
    await page.goto(`/en/shipment/${shipmentId}`);
    await expect(page.getByRole("status")).toBeHidden();
    const card = packList(page);
    await card.getByRole("button", { name: "Add pack list" }).click();

    // Opening the editor puts focus on the first row's size field.
    await expect(row(page, 1).size).toBeFocused();
    await pickCombobox(row(page, 1).size, "1 · STY-E2E-01 — RED / S");
    await expect(card.getByText("100 of 100 left")).toBeVisible();
    await row(page, 1).cartons.fill("4");
    await row(page, 1).units.fill("25");
    await card.getByRole("button", { name: "Add row" }).click();
    await expect(row(page, 2).size).toBeFocused();
    await pickCombobox(row(page, 2).size, "1 · STY-E2E-01 — BLUE / M");
    await row(page, 2).cartons.fill("2");
    await row(page, 2).units.fill("25");

    // Live while editing: the running total, and the note that it misses the consignment's 10.
    await expect(card.getByText("Rows so far: 6 cartons, 150 units.")).toBeVisible();
    await expect(
      card.getByText("The pack list totals 6 cartons and the consignment has 10. Dispatch needs the two to match."),
    ).toBeVisible();
    await expectNoSeriousViolations(page);

    await card.getByRole("button", { name: "Save pack list" }).click();
    await page.waitForURL(new RegExp(`/en/shipment/${shipmentId}$`));
    await expect(page.getByRole("status")).toBeHidden();

    // Read view: one row per packed size, numbers right-aligned, then the totals row.
    const table = card.getByRole("table");
    const lines = table.getByRole("row").filter({ has: page.getByRole("cell") });
    await expect(lines).toHaveCount(3); // 2 packed sizes + the totals row
    await expect(lines.nth(0)).toContainText("1 · STY-E2E-01");
    await expect(lines.nth(0)).toContainText("RED / S");
    await expect(lines.nth(0).getByRole("cell")).toHaveText(["1 · STY-E2E-01", "RED / S", "4", "25", "100"]);
    await expect(lines.nth(1).getByRole("cell")).toHaveText(["1 · STY-E2E-01", "BLUE / M", "2", "25", "50"]);
    await expect(lines.nth(2)).toContainText("Total");
    await expect(lines.nth(2).getByRole("cell")).toHaveText(["6", "", "150"]);
    // The saved list still disagrees with the consignment: the note names both numbers.
    await expect(
      card.getByText("The pack list totals 6 cartons and the consignment has 10. Dispatch needs the two to match."),
    ).toBeVisible();
    await expectNoSeriousViolations(page);
  });

  test("an over-allocation is refused on its own fields and every entered value survives", async ({ page }) => {
    await page.goto(`/en/shipment/${shipmentId}`);
    await expect(page.getByRole("status")).toBeHidden();
    const card = packList(page);
    await card.getByRole("button", { name: "Edit pack list" }).click();

    // The saved rows seed the editor. Row 1's size field has focus on open, and a focused house
    // Combobox is an open filter box: the saved choice is the selected option of the list, and its
    // label is back in the input once the list closes.
    await expect(row(page, 1).size).toBeFocused();
    await expect(page.getByRole("option", { name: "1 · STY-E2E-01 — RED / S", exact: true })).toHaveAttribute(
      "aria-selected",
      "true",
    );
    await row(page, 1).size.press("Escape");
    await expect(row(page, 1).size).toHaveValue("1 · STY-E2E-01 — RED / S");
    await expect(row(page, 1).cartons).toHaveValue("4");
    await expect(row(page, 1).units).toHaveValue("25");
    await expect(row(page, 2).size).toHaveValue("1 · STY-E2E-01 — BLUE / M");

    // RED / S is ordered at 100: 5 × 25 = 125 is 25 too many.
    await row(page, 1).cartons.fill("5");
    await card.getByRole("button", { name: "Save pack list" }).click();

    await expect(card.getByRole("alert")).toContainText("Some fields need attention. See the notes below.");
    const message = "The quantity is more than the order still has open. Lower the cartons or the units per carton.";
    await expect(page.getByText(message)).toHaveCount(2); // once per failing field
    // Only the two fields that form the quantity are marked; row 2 is untouched.
    await expect(row(page, 1).cartons).toHaveAttribute("aria-invalid", "true");
    await expect(row(page, 1).cartons).toHaveAccessibleDescription(message);
    await expect(row(page, 1).units).toHaveAttribute("aria-invalid", "true");
    await expect(row(page, 1).size).not.toHaveAttribute("aria-invalid", "true");
    await expect(row(page, 2).cartons).not.toHaveAttribute("aria-invalid", "true");
    await expect(row(page, 2).units).not.toHaveAttribute("aria-invalid", "true");
    // House form-preservation rule: the page never reloaded, so nothing was lost.
    await expect(page).toHaveURL(new RegExp(`/en/shipment/${shipmentId}$`));
    await expect(row(page, 1).size).toHaveValue("1 · STY-E2E-01 — RED / S");
    await expect(row(page, 1).cartons).toHaveValue("5");
    await expect(row(page, 1).units).toHaveValue("25");
    await expect(row(page, 2).size).toHaveValue("1 · STY-E2E-01 — BLUE / M");
    await expect(row(page, 2).cartons).toHaveValue("2");
    await expect(row(page, 2).units).toHaveValue("25");

    // The fix saves, and the read view is back.
    await row(page, 1).cartons.fill("4");
    await card.getByRole("button", { name: "Save pack list" }).click();
    await page.waitForURL(new RegExp(`/en/shipment/${shipmentId}$`));
    await expect(page.getByRole("status")).toBeHidden();
    await expect(card.getByRole("table").getByRole("row").nth(1).getByRole("cell")).toHaveText([
      "1 · STY-E2E-01",
      "RED / S",
      "4",
      "25",
      "100",
    ]);
  });

  test("dispatch is refused while the list disagrees with the cartons, then succeeds once aligned", async ({
    page,
  }) => {
    await page.goto(`/en/shipment/${shipmentId}`);
    await expect(page.getByRole("status")).toBeHidden();
    const card = packList(page);

    // 6 packed cartons under a 10-carton consignment: the refusal is the panel's own banner.
    await page.getByRole("button", { name: "Dispatch" }).click();
    const confirm = page.getByRole("alertdialog").getByRole("button", { name: "Dispatch" });
    await confirm.click();
    const dialog = page.getByRole("alertdialog");
    await expect(dialog.getByRole("alert")).toContainText(
      "The pack list's carton total does not match the consignment's carton count. Make them match, then dispatch.",
    );
    await expect(page.getByText("Draft", { exact: true })).toBeVisible();
    await dialog.getByRole("button", { name: "Cancel" }).click();

    // Align the consignment: the shipment edit is the lever (revision-guarded on its own).
    await page.getByRole("link", { name: "Edit", exact: true }).click();
    await page.waitForURL(/\/edit$/);
    await page.locator("#shipment-cartons").fill("6");
    await page.getByRole("button", { name: "Save changes" }).click();
    await page.waitForURL(new RegExp(`/en/shipment/${shipmentId}$`));
    await expect(page.getByRole("status")).toBeHidden();
    // Body rows only (the header is a row too): two packed sizes, then the totals row.
    const lines = card.getByRole("table").getByRole("row").filter({ has: page.getByRole("cell") });
    await expect(lines.nth(2)).toContainText("Total");
    await expect(
      card.getByText("The pack list totals 6 cartons and the consignment has 10. Dispatch needs the two to match."),
    ).toHaveCount(0);

    // Reconciled: dispatch goes through and the list freezes with the consignment.
    await page.getByRole("button", { name: "Dispatch" }).click();
    await page.getByRole("alertdialog").getByRole("button", { name: "Dispatch" }).click();
    await page.waitForURL(new RegExp(`/en/shipment/${shipmentId}$`));
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Dispatched", { exact: true })).toBeVisible();
    await expect(lines.nth(2).getByRole("cell")).toHaveText(["6", "", "150"]);
    await expect(card.getByRole("button", { name: "Edit pack list" })).toHaveCount(0);
    await expect(card.getByRole("button", { name: "Add pack list" })).toHaveCount(0);
    await expect(card.getByRole("combobox")).toHaveCount(0);

    // Bangla is a first-class locale: the same card, Bangla labels, Latin codes.
    await page.goto(`/bn/shipment/${shipmentId}`);
    await expect(page.getByRole("status")).toBeHidden();
    const bnCard = page.getByRole("region", { name: "প্যাক তালিকা" });
    await expect(bnCard.getByRole("columnheader", { name: "প্রতি কার্টনে ইউনিট" })).toBeVisible();
    const bnLines = bnCard.getByRole("table").getByRole("row").filter({ has: page.getByRole("cell") });
    await expect(bnLines.nth(0).getByRole("cell")).toHaveText([
      "1 · STY-E2E-01",
      "RED / S",
      "4",
      "25",
      "100",
    ]);
    await expect(bnLines.nth(2)).toContainText("মোট");
  });
});

// API pins that complement the UI journey (same scratch DB). The read model's options are what
// the editor offers: every ordered size of the order, and nothing outside it. How much of a size
// is already allocated is recomputed here from the order's other shipments — other specs park
// their own consignments with pack lines on this order too, so the absolute numbers are not
// this spec's to pin (the integration suite does that); the rule is.
type PackLine = { orderLineId: string; colorCode: string; sizeCode: string; cartons: number; qty: number };
type PackOption = {
  orderLineId: string;
  orderLineNo: number;
  styleCode: string;
  colorCode: string;
  sizeCode: string;
  orderedQty: number;
  allocatedQty: number;
  remainingQty: number;
};
type PackList = { revision: number; status: string; lines: PackLine[]; options: PackOption[] };
type ShipmentRow = { id: string; code: string; customerOrderId: string };

const cellKey = (cell: { orderLineId: string; colorCode: string; sizeCode: string }) =>
  `${cell.orderLineId}|${cell.colorCode}|${cell.sizeCode}`;

test.describe("shipment pack list API pins", () => {
  test("the read model offers every ordered size and counts only the other shipments' lines", async () => {
    const shipments = await envelope<ShipmentRow[]>(await apiGet("/shp/shipments?pageSize=100"));
    const mine = shipments.find((s) => s.code.startsWith("SHP-E2E-PK-"));
    if (!mine) throw new Error("no shipment starts with SHP-E2E-PK-");
    const pack = await envelope<PackList>(await apiGet(`/shp/shipments/${mine.id}/pack-list`));

    expect(pack.status).toBe("Dispatched");
    expect(pack.lines.map((line) => `${line.colorCode} / ${line.sizeCode}`)).toEqual(["RED / S", "BLUE / M"]);

    // The journey's order: one line, four sizes at 100 each, in a stable order.
    expect(pack.options.map((o) => `${o.orderLineNo} · ${o.styleCode} — ${o.colorCode} / ${o.sizeCode}`)).toEqual([
      "1 · STY-E2E-01 — BLUE / M",
      "1 · STY-E2E-01 — BLUE / S",
      "1 · STY-E2E-01 — RED / M",
      "1 · STY-E2E-01 — RED / S",
    ]);
    expect(pack.options.map((o) => o.orderedQty)).toEqual([100, 100, 100, 100]);
    expect(new Set(pack.options.map((o) => o.orderLineId)).size).toBe(1);

    // Allocated = what the order's OTHER shipments pack in that size, whatever their status;
    // remaining = ordered − allocated. The 150 units this consignment itself packs (100 of
    // RED / S, 50 of BLUE / M) are not part of it.
    const packedElsewhere = new Map<string, number>();
    for (const sibling of shipments.filter((s) => s.customerOrderId === mine.customerOrderId && s.id !== mine.id)) {
      const list = await envelope<PackList>(await apiGet(`/shp/shipments/${sibling.id}/pack-list`));
      for (const line of list.lines) {
        packedElsewhere.set(cellKey(line), (packedElsewhere.get(cellKey(line)) ?? 0) + line.qty);
      }
    }
    for (const option of pack.options) {
      expect(option.allocatedQty, `${option.colorCode} / ${option.sizeCode} allocated`).toBe(
        packedElsewhere.get(cellKey(option)) ?? 0,
      );
      expect(option.remainingQty, `${option.colorCode} / ${option.sizeCode} remaining`).toBe(
        option.orderedQty - option.allocatedQty,
      );
    }
  });
});

