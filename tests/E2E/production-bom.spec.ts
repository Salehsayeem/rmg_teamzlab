import { expect, test, type Page } from "@playwright/test";
import { apiGet, apiPost, envelope, pickCombobox, STATE_FILE } from "./harness";

/**
 * Production BOM snapshot (R-ENG-1) through the UI. Runs after flow.spec.ts, whose journey leaves
 * STY-E2E-01 v1 with a Released one-line BOM (1.5 kg of RM-FAB-01 per unit, no waste), the buyer
 * BUY-E2E-01 and the admin storage state every test here rides. The order WITHOUT a material list
 * is seeded here through the API helpers: a second style that is approved and never gets a BOM.
 * Codes carry a timestamp so a rerun on a surviving database cannot collide.
 */

const STAMP = Date.now();
const PREVIEW_NOTE =
  "Preview of the style version's released BOM. When the order is released, this list is saved with it.";
const BLOCKED_NOTE = "This order cannot be released until its style version has a released BOM.";
const NO_BOM_BANNER = "This order cannot be released: its style version has no released BOM.";

// 1.5 kg × 1 000 pcs, no waste — what the one BOM line needs for the whole order.
const REQUIRED = "1500";

// The material-list card is a labelled region; its rows are read by the material code.
const card = (page: Page, title = "Material list") => page.getByRole("region", { name: title });

test.describe.serial("production BOM snapshot", () => {
  test.use({ storageState: STATE_FILE });

  let releasedOrderId = "";

  test("a Draft order previews the released BOM, and releasing it captures exactly that list", async ({ page }) => {
    await page.goto("/en/production/new");
    await page.getByRole("status").waitFor({ state: "hidden" });
    await page.getByLabel("Order no.").fill(`PRO-E2E-BOM-${STAMP}`);
    await pickCombobox(page.getByLabel("Approved style version"), "STY-E2E-01 · v1");
    await page.getByLabel("Planned qty").fill("1000");
    await page.getByLabel("Order date").fill("2026-12-01");
    await page.getByLabel("Due date").fill("2027-01-15");
    await page.getByRole("button", { name: "Create production order" }).click();
    await page.waitForURL(/\/en\/production\/[0-9a-f-]{36}$/);
    releasedOrderId = page.url().split("/").pop() ?? "";
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Draft", { exact: true })).toBeVisible();

    // Preview: the card says what it is showing, and the figures are for THIS order's planned qty.
    const list = card(page);
    await expect(list.getByText(PREVIEW_NOTE)).toBeVisible();
    await expect(list.getByText("For a planned quantity of 1000")).toBeVisible();
    const row = list.getByRole("row").filter({ hasText: "RM-FAB-01" });
    await expect(row).toContainText("Cotton single jersey 180 gsm");
    await expect(row.getByRole("cell", { name: "KG", exact: true })).toBeVisible();
    await expect(row.getByRole("cell", { name: "1.5", exact: true })).toBeVisible();
    await expect(row.getByRole("cell", { name: REQUIRED, exact: true })).toBeVisible();
    await expect(list.getByRole("row").filter({ hasText: "Total" })).toContainText(`${REQUIRED} KG`);

    // Release through the decision panel: the redirect lands back on the detail page.
    await page.getByRole("button", { name: "Release" }).click();
    await page.getByRole("alertdialog").getByRole("button", { name: "Release" }).click();
    await expect(page.getByText("Released", { exact: true })).toBeVisible();
    await expect(page.getByRole("status")).toBeHidden();

    // Captured: the same figures, now frozen — and the preview note is gone with the action panel.
    const captured = card(page);
    await expect(captured.getByText(PREVIEW_NOTE)).toHaveCount(0);
    await expect(captured.getByRole("row").filter({ hasText: "RM-FAB-01" }).getByRole("cell", { name: REQUIRED, exact: true })).toBeVisible();
    await expect(captured.getByRole("row").filter({ hasText: "Total" })).toContainText(`${REQUIRED} KG`);
    await expect(page.getByRole("button", { name: "Release" })).toHaveCount(0);

    // The list on the wire is the captured one, not a live view of the BOM.
    const bom = await envelope<{ productionOrderId: string; orderStatus: string; source: string; lines: { materialCode: string; requiredQty: number }[] }>(
      await apiGet(`/eng/production-orders/${releasedOrderId}/bom`),
    );
    expect(bom.orderStatus).toBe("Released");
    expect(bom.source).toBe("Snapshot");
    expect(bom.lines.map((line) => [line.materialCode, line.requiredQty])).toEqual([["RM-FAB-01", 1500]]);
  });

  test("a Draft order on a version without a BOM shows the blocker, and release is refused by name", async ({ page }) => {
    // Seed the no-BOM version through the API: buyer BUY-E2E-01 (flow journey) → style → approve.
    const buyers = await envelope<{ code: string; id: string }[]>(await apiGet("/ord/buyers?pageSize=100"));
    const buyerId = buyers.find((buyer) => buyer.code === "BUY-E2E-01")!.id;
    const style = await envelope<{ id: string; versions: { id: string }[] }>(
      await apiPost("/pdm/styles", {
        code: `STY-E2E-NOBOM-${STAMP}`,
        name: "E2E No Bom Style",
        buyerId,
        variants: [{ colorCode: "RED", sizeCode: "M" }],
      }),
    );
    await envelope(await apiPost(`/pdm/styles/${style.id}/approve`));
    const order = await envelope<{ id: string }>(
      await apiPost("/eng/production-orders", {
        code: `PRO-E2E-NOBOM-${STAMP}`,
        styleVersionId: style.versions[0].id,
        plannedQty: 100,
        orderDate: "2026-12-01",
        dueDate: "2027-01-15",
      }),
    );

    await page.goto(`/en/production/${order.id}`);
    await expect(page.getByRole("status")).toBeHidden();
    const list = card(page);
    await expect(list.getByText(BLOCKED_NOTE)).toBeVisible();
    await expect(list.getByRole("table")).toHaveCount(0);

    // The decision still ends at the API's stable rule: the banner names it and the order stays Draft.
    await page.getByRole("button", { name: "Release" }).click();
    await page.getByRole("alertdialog").getByRole("button", { name: "Release" }).click();
    await expect(page.getByText(NO_BOM_BANNER)).toBeVisible();
    await expect(page.getByText("Draft", { exact: true })).toBeVisible();
    // The blocker note is still there under the banner — the reason did not go away.
    await expect(card(page).getByText(BLOCKED_NOTE)).toBeVisible();
  });

  test("bn detail shows the captured list with Bangla labels and Latin codes", async ({ page }) => {
    await page.goto(`/bn/production/${releasedOrderId}`);
    await expect(page.getByRole("status")).toBeHidden();
    const list = card(page, "মালের তালিকা");
    await expect(list.getByRole("columnheader", { name: "প্রয়োজনীয় পরিমাণ" })).toBeVisible();
    await expect(list.getByRole("columnheader", { name: "একক (UoM)" })).toBeVisible();
    const row = list.getByRole("row").filter({ hasText: "RM-FAB-01" });
    await expect(row).toContainText("Cotton single jersey 180 gsm");
    // Codes, UOMs and numbers stay as they are; only the labels are Bangla.
    await expect(row.getByRole("cell", { name: "KG", exact: true })).toBeVisible();
    await expect(row.getByRole("cell", { name: REQUIRED, exact: true })).toBeVisible();
    await expect(list.getByRole("row").filter({ hasText: "মোট" })).toContainText(`${REQUIRED} KG`);
  });
});
