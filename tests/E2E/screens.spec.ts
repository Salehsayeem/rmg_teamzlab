import { expect, test, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import path from "node:path";
import {
  adminTokenClaims,
  adminTokenSignatureBroken,
  apiGet,
  apiPost,
  apiPut,
  contextWithToken,
  envelope,
  pageAlerts,
  pickCombobox,
  saveStateTourDismissed,
  STATE_FILE,
} from "./harness";

/**
 * Wave-1 screen pins: one describe per new screen (account, materials, users,
 * audit, facilities), role/aria-based per house conventions. Runs after
 * flow.spec.ts (alphabetical, workers: 1) so the single UI login's storage
 * state exists — the admin tests here ride it, tour-free. Two extra UI logins
 * (merchandiser, approver) write role-specific states for the perm-gating pins.
 */

const MERCH_STATE = path.join(__dirname, ".run", "state-merch.json");
const APPROVER_STATE = path.join(__dirname, ".run", "state-approver.json");

// Sampling lifecycle rounds: created+sent by the merchandiser probes below
// (ids pulled from the landing URL), decided by the approver probes. LC3 stays
// Sent so the screenshots/a11y sweeps always have an actionable round.
let smpSentId = "";
let smpRejectId = "";
let smpLeftSentId = "";
let engDraftId = "";
let shpShipmentId = "";

test.describe.serial("role sessions", () => {
  test("merchandiser quick sign-in writes its storage state", async ({ page }) => {
    await page.goto("/en/login");
    await page.getByRole("button", { name: "Merchandiser" }).click();
    await page.waitForURL("**/en/dashboard");
    await expect(page.getByRole("status")).toBeHidden();
    await saveStateTourDismissed(page, MERCH_STATE);
  });

  test("approver quick sign-in writes its storage state", async ({ page }) => {
    await page.goto("/en/login");
    await page.getByRole("button", { name: "Approver" }).click();
    await page.waitForURL("**/en/dashboard");
    await expect(page.getByRole("status")).toBeHidden();
    await saveStateTourDismissed(page, APPROVER_STATE);
  });
});

test.describe("account page", () => {
  test.use({ storageState: STATE_FILE });

  test("header avatar opens the account page with the session identity", async ({ page }) => {
    await page.goto("/en/dashboard");
    await page.getByRole("link", { name: "Account" }).click();
    await page.waitForURL("**/en/account");
    await expect(page.getByRole("heading", { name: "Account" })).toBeVisible();
    // Claims carried by the session JWT: name, email, roles, tenant.
    await expect(page.getByRole("definition").filter({ hasText: "admin@tzl.demo" })).toBeVisible();
    await expect(page.getByRole("definition").filter({ hasText: "TeamzLab Demo Ltd." })).toBeVisible();
    const rolesRow = page.locator("dl > div").filter({ hasText: "Roles" });
    await expect(rolesRow.getByRole("definition")).toHaveText("Admin");
  });

  test("bn account page renders Bangla labels", async ({ page }) => {
    await page.goto("/bn/account");
    await expect(page.getByRole("heading", { name: "অ্যাকাউন্ট" })).toBeVisible();
    await expect(page.getByRole("definition").filter({ hasText: "admin@tzl.demo" })).toBeVisible();
  });

  // Review fix (admin-invites wave): a failed settings prefill used to fall back to
  // guessed defaults (locale en, maker-checker OFF) — and the next save force-wrote
  // them, silently resetting the workspace's maker-checker policy. When the stored
  // values cannot be read, there must be no form to save from. The prefill read runs
  // on the server, out of page.route()'s reach: the session's signature is broken so
  // the API really refuses it while the web still decodes the admin's claims.
  test("a failed settings prefill renders a retry state, never a defaulted form", async ({ browser }) => {
    const ctx = await contextWithToken(browser, adminTokenSignatureBroken());
    const page = await ctx.newPage();
    await page.goto("/en/account");
    // The profile block rides the JWT claims and still renders...
    await expect(page.getByRole("definition").filter({ hasText: "admin@tzl.demo" })).toBeVisible();
    // ...but no editor: a defaulted form would force-write its guesses on the next save.
    await expect(pageAlerts(page)).toContainText("Could not load the workspace settings");
    await expect(page.locator("#tenant-name")).toHaveCount(0);
    await expect(page.locator("#tenant-mc")).toHaveCount(0);
    await expect(page.getByRole("button", { name: "Save changes" })).toHaveCount(0);
    // Retry reloads the same page — nothing was written.
    await expect(pageAlerts(page).getByRole("link", { name: "Retry" })).toHaveAttribute(
      "href",
      "/en/account",
    );
    await ctx.close();
  });
});

test.describe.serial("materials screens", () => {
  test.use({ storageState: STATE_FILE });

  test("nav link lists the seeded materials", async ({ page }) => {
    await page.goto("/en/dashboard");
    await page.getByRole("link", { name: "Materials" }).click();
    await page.waitForURL("**/en/materials");
    await expect(page.getByRole("heading", { name: "Materials", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "RM-FAB-01" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "RM-BTN-01" })).toBeVisible();
  });

  test("create material via the form lands back on the list", async ({ page }) => {
    await page.goto("/en/materials/new");
    await page.locator("#material-code").fill("MAT-E2E-01");
    await page.locator("#material-name").fill("E2E Buttons pack");
    await page.locator("#material-category").fill("Trims");
    const uomInput = page.locator("#material-uom");
    await uomInput.click();
    await page.getByRole("option", { name: "Piece (PC)" }).click();
    await page.getByRole("button", { name: "Create material" }).click();
    await page.waitForURL("**/en/materials");
    await expect(page.getByRole("cell", { name: "MAT-E2E-01" })).toBeVisible();
  });

  test("searchable uom combobox: six options filter to one, keyboard selects, Draft lands", async ({ page }) => {
    await page.goto("/en/materials/new");
    const input = page.locator("#material-uom");
    await input.click();
    await expect(page.getByRole("option")).toHaveCount(6);
    await input.press("ArrowUp");
    await expect(input).toHaveAttribute("aria-activedescendant", /-opt-5$/);
    await input.press("Escape");
    await expect(page.getByRole("option")).toHaveCount(0);
    await input.fill("piec");
    await expect(page.getByRole("option")).toHaveCount(1);
    await input.press("ArrowDown");
    await input.press("Enter");
    await expect(input).toHaveValue("Piece (PC)");
    await expect(page.locator('input[name="baseUomCode"][type="hidden"]')).toHaveValue("PC");
    await page.locator("#material-code").fill("MAT-E2E-02");
    await page.locator("#material-name").fill("E2E Combobox pack");
    await page.locator("#material-category").fill("Trims");
    await page.getByRole("button", { name: "Create material" }).click();
    await page.waitForURL("**/en/materials");
    await expect(page.getByRole("cell", { name: "MAT-E2E-02" })).toBeVisible();
  });

  test("bn materials page renders Bangla labels with Latin codes", async ({ page }) => {
    await page.goto("/bn/materials");
    await expect(page.getByRole("heading", { name: "উপকরণ", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "RM-FAB-01" })).toBeVisible();
  });
});

test.describe("materials screens — role gating", () => {
  test.describe("as merchandiser", () => {
    test.use({ storageState: MERCH_STATE });

    test("sees the list and the create affordance", async ({ page }) => {
      await page.goto("/en/materials");
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("cell", { name: "RM-FAB-01" })).toBeVisible();
      await expect(page.getByRole("link", { name: "New material" })).toBeVisible();
    });
  });

  test.describe("as approver", () => {
    test.use({ storageState: APPROVER_STATE });

    test("sees the list but no create affordance", async ({ page }) => {
      await page.goto("/en/materials");
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("cell", { name: "RM-FAB-01" })).toBeVisible();
      await expect(page.getByRole("link", { name: "New material" })).toBeHidden();
    });
  });
});

test.describe.serial("users screens", () => {
  test.use({ storageState: STATE_FILE });

  test("nav link lists the seeded users", async ({ page }) => {
    await page.goto("/en/dashboard");
    await page.getByRole("link", { name: "Users" }).click();
    await page.waitForURL("**/en/users");
    await expect(page.getByRole("heading", { name: "Users", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "admin@tzl.demo" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "merchandiser@tzl.demo" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "approver@tzl.demo" })).toBeVisible();
  });

  test("create user via the form lands back on the list", async ({ page }) => {
    await page.goto("/en/users/new");
    await page.locator("#user-email").fill("e2e-user@tzl.demo");
    await page.locator("#user-name").fill("E2E User");
    await page.locator("#user-password").fill("E2e#12345");
    await page.getByRole("checkbox", { name: "Merchandiser" }).check();
    await page.getByRole("button", { name: "Create user" }).click();
    await page.waitForURL("**/en/users");
    await expect(page.getByRole("cell", { name: "e2e-user@tzl.demo" })).toBeVisible();
  });

  test("deactivate then reactivate a user from the list", async ({ page }) => {
    await page.goto("/en/users");
    const row = page.getByRole("row").filter({ hasText: "e2e-user@tzl.demo" });
    await row.getByRole("button", { name: "Deactivate" }).click();
    await expect(row.getByText("Inactive")).toBeVisible();
    await row.getByRole("button", { name: "Reactivate" }).click();
    await expect(row.getByText("Active").first()).toBeVisible();
  });

  test("bn users page renders Bangla labels with Latin emails", async ({ page }) => {
    await page.goto("/bn/users");
    await expect(page.getByRole("heading", { name: "ব্যবহারকারীরা", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "admin@tzl.demo" })).toBeVisible();
  });

  // Review fix (admin-invites wave): the roles editor closed the moment Save was
  // pressed, so a failed save threw away every tick. The action POST is aborted here —
  // the call itself fails, which is harsher than an error result — and the editor must
  // hold the selection for a retry. e2e-user is the target so a missed intercept can
  // only ever touch the suite's own fixture.
  test("a failed role save keeps the editor open with the ticks intact", async ({ page }) => {
    const actionPost = (url: URL) => url.pathname === "/en/users";
    await page.route(actionPost, (route) =>
      route.request().method() === "POST" ? route.abort() : route.continue(),
    );
    await page.goto("/en/users");
    const row = page.getByRole("row").filter({ hasText: "e2e-user@tzl.demo" });
    await row.getByRole("button", { name: "Edit roles" }).click();
    await row.getByRole("checkbox", { name: "Approver" }).check();
    await row.getByRole("button", { name: "Save roles" }).click();

    // The failure is announced...
    const alert = pageAlerts(page);
    await expect(alert).toContainText("e2e-user@tzl.demo");
    await expect(alert).toContainText("Cannot reach the server. Please try again.");
    // ...and the editor is still open with exactly the ticks the user made.
    await expect(row.getByRole("button", { name: "Save roles" })).toBeEnabled();
    await expect(row.getByRole("checkbox", { name: "Merchandiser" })).toBeChecked();
    await expect(row.getByRole("checkbox", { name: "Approver" })).toBeChecked();

    // The retry goes through: the editor closes only once the action resolves.
    await page.unroute(actionPost);
    await row.getByRole("button", { name: "Save roles" }).click();
    await expect(row.getByRole("button", { name: "Save roles" })).toHaveCount(0);
    await expect(alert).toHaveCount(0);
    await expect(row.getByText("Approver", { exact: true })).toBeVisible();
  });
});

test.describe.serial("form preservation", () => {
  test.use({ storageState: STATE_FILE });

  test("buyer create failure preserves header + contact values (en)", async ({ page }) => {
    await page.goto("/en/buyers/new");
    await page.locator("#buyer-name").fill("E2E Preserve Buyer");
    await page.locator("#buyer-country").fill("France");
    await page.locator("#buyer-currency").fill("EUR");
    await page.locator("#contact-name-1").fill("Grace Lee");
    await page.locator("#contact-email-1").fill("grace@buyer.example");
    await page.getByRole("button", { name: "Create buyer" }).click();
    await expect(page.locator("#buyer-code-error")).toBeVisible();
    await expect(page.locator("#buyer-name")).toHaveValue("E2E Preserve Buyer");
    await expect(page.locator("#buyer-country")).toHaveValue("France");
    await expect(page.locator("#buyer-currency")).toHaveValue("EUR");
    await expect(page.locator("#contact-name-1")).toHaveValue("Grace Lee");
    await expect(page.locator("#contact-email-1")).toHaveValue("grace@buyer.example");
  });

  test("buyer create failure preserves Bangla values (bn)", async ({ page }) => {
    await page.goto("/bn/buyers/new");
    await page.locator("#buyer-name").fill("প্রিজার্ভ বায়ার");
    await page.locator("#buyer-country").fill("জার্মানি");
    await page.locator("#contact-name-1").fill("রহিম উদ্দিন");
    await page.getByRole("button", { name: "ক্রেতা তৈরি করুন" }).click();
    await expect(page.locator("#buyer-code-error")).toBeVisible();
    await expect(page.locator("#buyer-name")).toHaveValue("প্রিজার্ভ বায়ার");
    await expect(page.locator("#buyer-country")).toHaveValue("জার্মানি");
    await expect(page.locator("#contact-name-1")).toHaveValue("রহিম উদ্দিন");
  });

  test("user create failure preserves values and checked roles", async ({ page }) => {
    await page.goto("/en/users/new");
    await page.locator("#user-email").fill("admin@tzl.demo");
    await page.locator("#user-name").fill("E2E Preserve User");
    await page.locator("#user-password").fill("E2e#12345");
    await page.getByRole("checkbox", { name: "Merchandiser" }).check();
    await page.getByRole("checkbox", { name: "Approver" }).check();
    await page.getByRole("button", { name: "Create user" }).click();
    await expect(page.locator("#user-email-error")).toBeVisible();
    await expect(page.locator("#user-name")).toHaveValue("E2E Preserve User");
    await expect(page.locator("#user-password")).toHaveValue("E2e#12345");
    await expect(page.getByRole("checkbox", { name: "Merchandiser" })).toBeChecked();
    await expect(page.getByRole("checkbox", { name: "Approver" })).toBeChecked();
  });
});

test.describe.serial("order form comboboxes", () => {
  test.use({ storageState: STATE_FILE });

  test("keyboard select buyer + style version, currency autofill fires, Draft lands", async ({ page }) => {
    await page.goto("/en/orders/new");
    await page.locator("#order-code").fill("ORD-E2E-COMBO-1");
    await page.locator("#order-currency").fill("BDT");
    const buyer = page.locator("#order-buyer");
    await buyer.fill("BUY-E2E-01");
    await expect(page.getByRole("option")).toHaveCount(1);
    await buyer.press("ArrowDown");
    await buyer.press("Enter");
    await expect(buyer).toHaveValue(/BUY-E2E-01/);
    // Currency autofill: selecting the buyer overwrites the typed currency.
    await expect(page.locator("#order-currency")).toHaveValue("USD");
    const version = page.locator("#order-line-0-version");
    await version.fill("STY-E2E-01");
    await expect(page.getByRole("option")).toHaveCount(1);
    await version.press("ArrowDown");
    await version.press("Enter");
    await expect(version).toHaveValue(/STY-E2E-01/);
    await page.locator("#order-po").fill("PO-COMBO-01");
    await page.locator("#order-date").fill("2026-12-01");
    await page.locator("#order-line-0-price").fill("5.5");
    for (const cell of ["RED / S Qty", "RED / M Qty", "BLUE / S Qty", "BLUE / M Qty"])
      await page.getByLabel(cell).fill("10");
    await page.getByLabel("Line 1 Ship date 1").fill("2027-01-15");
    await page.getByLabel("Line 1 Qty 1").fill("40");
    await page.getByRole("button", { name: "Capture order" }).click();
    await page.waitForURL("**/en/orders/*");
    await expect(page.getByText("Draft").first()).toBeVisible();
  });
});

test.describe.serial("buyer edit", () => {
  test.use({ storageState: STATE_FILE });

  test("edit journey: Edit link → change fields + contacts → save → detail reflects", async ({ page }) => {
    const res = await apiPost("/ord/buyers", {
      code: `BUY-ED-${Date.now()}`,
      name: "Edit Target Ltd",
      country: "BD",
      currency: "USD",
      contacts: [{ name: "Old Contact", email: "old@edit.demo", phone: "123" }],
    });
    const buyer = await envelope<{ id: string; code: string; contacts: { name: string }[] }>(res);
    await page.goto(`/en/buyers/${buyer.id}`);
    await page.getByRole("link", { name: "Edit" }).click();
    await page.waitForURL("**/edit");
    // Code is immutable post-create: shown read-only with the fixture value (tripwire for a
    // regression to an empty, editable code input).
    await expect(page.locator("#buyer-code")).toBeDisabled();
    await expect(page.locator("#buyer-code")).toHaveValue(buyer.code);
    // The edit page rides the same axe bar as the sweep (fixture-GUID route, so in-journey).
    const axe = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa"]).analyze();
    expect(axe.violations.filter((v) => v.impact === "serious" || v.impact === "critical")).toEqual([]);
    await page.locator("#buyer-name").fill("Edited Buyer Ltd");
    await page.locator("#contact-name-1").fill("New Contact");
    await page.getByRole("button", { name: "Save changes" }).click();
    await page.waitForURL(/\/en\/buyers\/[0-9a-f-]{36}$/);
    await expect(page.getByText("Edited Buyer Ltd").first()).toBeVisible();
    await expect(page.getByText("New Contact")).toBeVisible();
    await expect(page.getByText("Old Contact")).toHaveCount(0);
  });
});

test.describe.serial("material edit", () => {
  test.use({ storageState: STATE_FILE });

  test("edit journey: row Edit link → change name + uom → save → list reflects", async ({ page }) => {
    const code = `MAT-ED-${Date.now()}`;
    const res = await apiPost("/pdm/materials", { code, name: "Edit Target", category: "Trims", baseUomCode: "PC" });
    const material = await envelope<{ id: string }>(res);
    await page.goto("/en/materials");
    const row = page.getByRole("row").filter({ hasText: code });
    await row.getByRole("link", { name: "Edit" }).click();
    await page.waitForURL("**/edit");
    // The edit page rides the same axe bar as the sweep (fixture-GUID route, so in-journey).
    const axe = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa"]).analyze();
    expect(axe.violations.filter((v) => v.impact === "serious" || v.impact === "critical")).toEqual([]);
    await page.locator("#material-name").fill("Edited Material");
    await page.locator("#material-uom").click();
    await page.getByRole("option", { name: "Kilogram (KG)" }).click();
    await page.getByRole("button", { name: "Save changes" }).click();
    await page.waitForURL("**/en/materials");
    await expect(page.getByRole("cell", { name: "Edited Material" })).toBeVisible();
    await expect(page.getByRole("row").filter({ hasText: code })).toContainText("KG");
  });
});

test.describe.serial("style edit", () => {
  test.use({ storageState: STATE_FILE });

  test("edit journey: Draft style Edit → rename → save → detail reflects (+axe)", async ({ page }) => {
    const buyer = await envelope<{ id: string }>(
      await apiPost("/ord/buyers", { code: `BUY-STYED-${Date.now()}`, name: "Style Edit Buyer", country: "BD", currency: "USD" }),
    );
    const style = await envelope<{ id: string }>(
      await apiPost("/pdm/styles", {
        code: `STY-ED-${Date.now()}`,
        name: "Style Edit Target",
        buyerId: buyer.id,
        variants: [{ colorCode: "NAVY", sizeCode: "M" }],
      }),
    );
    await page.goto(`/en/styles/${style.id}`);
    await page.getByRole("link", { name: "Edit" }).click();
    await page.waitForURL("**/edit");
    // The edit page rides the same axe bar as the sweep (fixture-GUID route, so in-journey).
    const axe = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa"]).analyze();
    expect(axe.violations.filter((v) => v.impact === "serious" || v.impact === "critical")).toEqual([]);
    await page.locator("#style-name").fill("Edited Style");
    await page.getByRole("button", { name: "Save changes" }).click();
    await page.waitForURL(/\/en\/styles\/[0-9a-f-]{36}$/);
    await expect(page.getByText("Edited Style").first()).toBeVisible();
  });
});

test.describe.serial("bom line edit", () => {
  test.use({ storageState: STATE_FILE });

  test("line edit journey: Edit row → change qty + uom → save line → grid reflects (+axe)", async ({ page }) => {
    const buyer = await envelope<{ id: string }>(
      await apiPost("/ord/buyers", { code: `BUY-BED-${Date.now()}`, name: "BomEdit Buyer", country: "BD", currency: "USD" }),
    );
    const style = await envelope<{ id: string; versions: { id: string }[] }>(
      await apiPost("/pdm/styles", {
        code: `STY-BED-${Date.now()}`,
        name: "BomEdit Style",
        buyerId: buyer.id,
        variants: [{ colorCode: "NAVY", sizeCode: "M" }],
      }),
    );
    const material = await envelope<{ id: string }>(
      await apiPost("/pdm/materials", { code: `MAT-BED-${Date.now()}`, name: "BomEdit Material", category: "Fabric", baseUomCode: "KG" }),
    );
    const secondMaterial = await envelope<{ id: string }>(
      await apiPost("/pdm/materials", { code: `MAT-BED2-${Date.now()}`, name: "BomEdit Material Two", category: "Fabric", baseUomCode: "KG" }),
    );
    const bom = await envelope<{ id: string }>(await apiPost("/pdm/boms", { styleVersionId: style.versions[0].id }));
    await apiPost(`/pdm/boms/${bom.id}/lines`, { materialId: material.id, qtyPerUnit: 1.5, uomCode: "KG", wastePct: 5 });
    await apiPost(`/pdm/boms/${bom.id}/lines`, { materialId: secondMaterial.id, qtyPerUnit: 3, uomCode: "KG", wastePct: 0 });
    await page.goto(`/en/styles/${style.id}/bom`);
    const row1 = page.getByRole("row").filter({ hasText: "BomEdit Material" }).first();
    await row1.getByRole("button", { name: "Edit", exact: true }).click();
    await expect(page.locator("#bom-line-edit-qty")).toBeVisible();
    const axe = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa"]).analyze();
    expect(axe.violations.filter((v) => v.impact === "serious" || v.impact === "critical")).toEqual([]);
    // A failed save echoes the submitted values into the still-open editor...
    await page.locator("#bom-line-edit-qty").fill("0");
    await page.getByRole("button", { name: "Save line" }).click();
    await expect(page.locator("#bom-line-edit-qty-error")).toBeVisible();
    // ...then the corrected save lands and the grid reflects it.
    await page.locator("#bom-line-edit-qty").fill("2.5");
    await page.locator("#bom-line-edit-uom").click();
    await page.getByRole("option", { name: "Piece (PC)" }).click();
    await page.getByRole("button", { name: "Save line" }).click();
    await page.waitForURL(/\/bom$/);
    await expect(page.getByRole("cell", { name: "2.5" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "PC" })).toBeVisible();
    // Re-opening the same row shows the saved value (2.5), not a stale echo.
    await row1.getByRole("button", { name: "Edit", exact: true }).click();
    await expect(page.locator("#bom-line-edit-qty")).toHaveValue("2.5");
    // A second line's editor opens with ITS OWN qty — the row-A echo must not leak across rows.
    const row2 = page.getByRole("row").filter({ hasText: "BomEdit Material Two" });
    await row2.getByRole("button", { name: "Edit", exact: true }).click();
    await expect(page.locator("#bom-line-edit-qty")).toHaveValue("3");
  });

  // Edit affordances are status-gated (perm alone is not enough): the flow journey's released
  // BOM shows no row Edit buttons — their save would only answer 422 INVALID_STATE.
  test("released BOM shows no line Edit buttons", async ({ page }) => {
    const styles = await envelope<{ code: string; id: string }[]>(await apiGet("/pdm/styles"));
    const styleId = styles.find((s) => s.code === "STY-E2E-01")!.id;
    await page.goto(`/en/styles/${styleId}/bom`);
    await expect(page.getByText("Released").first()).toBeVisible();
    await expect(page.getByRole("button", { name: "Edit", exact: true })).toHaveCount(0);
  });
});

test.describe.serial("order edit", () => {
  test.use({ storageState: STATE_FILE });

  test("grid edit journey: Draft order → edit PO + qty → save → detail reflects (+axe)", async ({ page }) => {
    const buyer = await envelope<{ id: string }>(
      await apiPost("/ord/buyers", { code: `BUY-OED-${Date.now()}`, name: "Order Edit Buyer", country: "BD", currency: "USD" }),
    );
    const style = await envelope<{ id: string; versions: { id: string }[] }>(
      await apiPost("/pdm/styles", {
        code: `STY-OED-${Date.now()}`,
        name: "Order Edit Style",
        buyerId: buyer.id,
        variants: [{ colorCode: "NAVY", sizeCode: "M" }],
      }),
    );
    await apiPost(`/pdm/styles/${style.id}/approve`);
    const po = `PO-OED-${Date.now()}`;
    const order = await envelope<{ id: string }>(
      await apiPost("/ord/customer-orders", {
        code: `ORD-OED-${Date.now()}`,
        buyerId: buyer.id,
        buyerPo: po,
        currency: "USD",
        orderDate: "2026-12-01",
        lines: [
          { styleVersionId: style.versions[0].id, price: 5, sizes: [{ colorCode: "NAVY", sizeCode: "M", qty: 100 }], schedules: [{ shipDate: "2027-01-15", qty: 100 }] },
        ],
      }),
    );
    await page.goto(`/en/orders/${order.id}`);
    await page.getByRole("link", { name: "Edit" }).click();
    await page.waitForURL("**/edit");
    // The edit page rides the same axe bar as the sweep (fixture-GUID route, so in-journey).
    const axe = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa"]).analyze();
    expect(axe.violations.filter((v) => v.impact === "serious" || v.impact === "critical")).toEqual([]);
    await page.locator("#order-po").fill("PO-EDITED-1");
    await page.getByLabel("NAVY / M Qty").fill("120");
    await page.getByRole("button", { name: "Save changes" }).click();
    await page.waitForURL(/\/en\/orders\/[0-9a-f-]{36}$/);
    await expect(page.getByText("PO-EDITED-1").first()).toBeVisible();
  });

  test("stale revision: an api bump between open and submit answers a 409 banner", async ({ page }) => {
    const buyer = await envelope<{ id: string }>(
      await apiPost("/ord/buyers", { code: `BUY-OSTALE-${Date.now()}`, name: "Order Stale Buyer", country: "BD", currency: "USD" }),
    );
    const style = await envelope<{ id: string; versions: { id: string }[] }>(
      await apiPost("/pdm/styles", {
        code: `STY-OSTALE-${Date.now()}`,
        name: "Order Stale Style",
        buyerId: buyer.id,
        variants: [{ colorCode: "NAVY", sizeCode: "M" }],
      }),
    );
    await apiPost(`/pdm/styles/${style.id}/approve`);
    const line = { styleVersionId: style.versions[0].id, price: 5, sizes: [{ colorCode: "NAVY", sizeCode: "M", qty: 10 }], schedules: [] as object[] };
    const order = await envelope<{ id: string; buyerId: string }>(
      await apiPost("/ord/customer-orders", {
        code: `ORD-OSTALE-${Date.now()}`,
        buyerId: buyer.id,
        buyerPo: `PO-OSTALE-${Date.now()}`,
        currency: "USD",
        orderDate: "2026-12-01",
        lines: [line],
      }),
    );
    await page.goto(`/en/orders/${order.id}/edit`);
    // Another writer lands first; the open editor is now stale.
    await apiPut(`/ord/customer-orders/${order.id}`, {
      buyerId: buyer.id,
      buyerPo: `PO-BUMP-${Date.now()}`,
      currency: "USD",
      orderDate: "2026-12-01",
      lines: [line],
      expectedRevision: 1,
    });
    await page.getByRole("button", { name: "Save changes" }).click();
    await expect(page.getByText("This order was changed by someone else. Reload and try again.")).toBeVisible();
  });
});

test.describe.serial("sampling round edit", () => {
  test.use({ storageState: STATE_FILE });

  test("edit journey: Draft round → change type + notes → save → detail reflects (+axe)", async ({ page }) => {
    const buyer = await envelope<{ id: string }>(
      await apiPost("/ord/buyers", { code: `BUY-SMPED-${Date.now()}`, name: "Smp Edit Buyer", country: "BD", currency: "USD" }),
    );
    const style = await envelope<{ id: string; versions: { id: string }[] }>(
      await apiPost("/pdm/styles", {
        code: `STY-SMPED-${Date.now()}`,
        name: "Smp Edit Style",
        buyerId: buyer.id,
        variants: [{ colorCode: "NAVY", sizeCode: "M" }],
      }),
    );
    await apiPost(`/pdm/styles/${style.id}/approve`);
    const round = await envelope<{ id: string }>(
      await apiPost("/smp/sampling-rounds", { code: `SMP-ED-${Date.now()}`, styleVersionId: style.versions[0].id, roundType: "Fit", notes: "initial" }),
    );
    await page.goto(`/en/sampling/${round.id}`);
    await page.getByRole("link", { name: "Edit" }).click();
    await page.waitForURL("**/edit");
    // The edit page rides the same axe bar as the sweep (fixture-GUID route, so in-journey).
    const axe = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa"]).analyze();
    expect(axe.violations.filter((v) => v.impact === "serious" || v.impact === "critical")).toEqual([]);
    await page.locator("#sampling-round-type").click();
    await page.getByRole("option", { name: "Proto" }).click();
    await page.locator("#sampling-notes").fill("Switched to proto");
    await page.getByRole("button", { name: "Save changes" }).click();
    await page.waitForURL(/\/en\/sampling\/[0-9a-f-]{36}$/);
    await expect(page.getByRole("definition").filter({ hasText: "Switched to proto" })).toBeVisible();
  });
});

test.describe.serial("production order edit", () => {
  test.use({ storageState: STATE_FILE });

  test("edit journey: Draft order → change qty → save → detail reflects (+axe)", async ({ page }) => {
    const buyer = await envelope<{ id: string }>(
      await apiPost("/ord/buyers", { code: `BUY-PRED-${Date.now()}`, name: "Prod Edit Buyer", country: "BD", currency: "USD" }),
    );
    const style = await envelope<{ id: string; versions: { id: string }[] }>(
      await apiPost("/pdm/styles", {
        code: `STY-PRED-${Date.now()}`,
        name: "Prod Edit Style",
        buyerId: buyer.id,
        variants: [{ colorCode: "NAVY", sizeCode: "M" }],
      }),
    );
    await apiPost(`/pdm/styles/${style.id}/approve`);
    const order = await envelope<{ id: string }>(
      await apiPost("/eng/production-orders", {
        code: `PRO-ED-${Date.now()}`,
        styleVersionId: style.versions[0].id,
        plannedQty: 1000,
        orderDate: "2026-12-01",
        dueDate: "2027-01-15",
      }),
    );
    await page.goto(`/en/production/${order.id}`);
    await page.getByRole("link", { name: "Edit" }).click();
    await page.waitForURL("**/edit");
    // The edit page rides the same axe bar as the sweep (fixture-GUID route, so in-journey).
    const axe = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa"]).analyze();
    expect(axe.violations.filter((v) => v.impact === "serious" || v.impact === "critical")).toEqual([]);
    await page.locator("#production-planned-qty").fill("1500");
    await page.getByRole("button", { name: "Save changes" }).click();
    await page.waitForURL(/\/en\/production\/[0-9a-f-]{36}$/);
    await expect(page.getByText("1500").first()).toBeVisible();
  });
});

test.describe.serial("shipment edit", () => {
  test.use({ storageState: STATE_FILE });

  test("edit journey: Draft shipment → change cartons → save → detail reflects (+axe)", async ({ page }) => {
    const buyer = await envelope<{ id: string }>(
      await apiPost("/ord/buyers", { code: `BUY-SHED-${Date.now()}`, name: "Shipment Edit Buyer", country: "BD", currency: "USD" }),
    );
    const style = await envelope<{ id: string; versions: { id: string }[] }>(
      await apiPost("/pdm/styles", {
        code: `STY-SHED-${Date.now()}`,
        name: "Shipment Edit Style",
        buyerId: buyer.id,
        variants: [{ colorCode: "NAVY", sizeCode: "M" }],
      }),
    );
    await apiPost(`/pdm/styles/${style.id}/approve`);
    const order = await envelope<{ id: string }>(
      await apiPost("/ord/customer-orders", {
        code: `ORD-SHED-${Date.now()}`,
        buyerId: buyer.id,
        buyerPo: `PO-SHED-${Date.now()}`,
        currency: "USD",
        orderDate: "2026-12-01",
        lines: [
          { styleVersionId: style.versions[0].id, price: 5, sizes: [{ colorCode: "NAVY", sizeCode: "M", qty: 100 }], schedules: [{ shipDate: "2027-01-15", qty: 100 }] },
        ],
      }),
    );
    // Confirmed only — you ship a Confirmed order, never a Draft (R-SHP-2).
    await envelope(await apiPost(`/ord/customer-orders/${order.id}/confirm`, { expectedRevision: 1 }));
    const shipment = await envelope<{ id: string }>(
      await apiPost("/shp/shipments", {
        code: `SHP-ED-${Date.now()}`,
        customerOrderId: order.id,
        facilityId: null,
        cartons: 10,
        shipmentDate: "2026-12-20",
        carrier: "Edit Air Cargo",
        consignmentNo: "CN-SHP-ED-1",
      }),
    );
    await page.goto(`/en/shipment/${shipment.id}`);
    await page.getByRole("link", { name: "Edit" }).click();
    await page.waitForURL("**/edit");
    // The edit page rides the same axe bar as the sweep (fixture-GUID route, so in-journey).
    const axe = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa"]).analyze();
    expect(axe.violations.filter((v) => v.impact === "serious" || v.impact === "critical")).toEqual([]);
    await page.locator("#shipment-cartons").fill("25");
    await page.getByRole("button", { name: "Save changes" }).click();
    await page.waitForURL(/\/en\/shipment\/[0-9a-f-]{36}$/);
    await expect(page.getByRole("definition").filter({ hasText: "25" })).toBeVisible();
  });
});

test.describe("users screens — role gating", () => {
  test.describe("as merchandiser", () => {
    test.use({ storageState: MERCH_STATE });

    test("no Users nav entry and the direct URL is refused", async ({ page }) => {
      await page.goto("/en/dashboard");
      await expect(page.getByRole("link", { name: "Users" })).toBeHidden();
      await page.goto("/en/users");
      await expect(page.getByText("You do not have permission to view users.")).toBeVisible();
    });
  });
});

test.describe.serial("audit screen", () => {
  test.use({ storageState: STATE_FILE });

  test("nav link lists audit entries and filters by entity type", async ({ page }) => {
    await page.goto("/en/dashboard");
    await page.getByRole("link", { name: "Audit" }).click();
    await page.waitForURL("**/en/audit");
    await expect(page.getByRole("heading", { name: "Audit log", level: 1 })).toBeVisible();
    // The journey's writes are audited with dotted commands (ord.buyer.create, …).
    await expect(page.getByRole("cell", { name: "ord.buyer.create" }).first()).toBeVisible();

    await page.locator("#audit-entity-type").fill("ord.customer_order");
    await page.getByRole("button", { name: "Apply filter" }).click();
    await expect(page.getByRole("heading", { name: "Audit log", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "ord.order.confirm" }).first()).toBeVisible();
    await expect(page.getByRole("cell", { name: "ord.buyer.create" })).toBeHidden();
  });

  test("bn audit page renders Bangla labels with Latin commands", async ({ page }) => {
    await page.goto("/bn/audit");
    await expect(page.getByRole("heading", { name: "অডিট লগ", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "ord.buyer.create" }).first()).toBeVisible();
  });
});

test.describe("audit screen — perm-driven nav", () => {
  test.describe("as merchandiser", () => {
    test.use({ storageState: MERCH_STATE });

    // audit.read is granted to every pilot role in the seed, so the Audit nav entry shows for
    // merchandisers too (roadmap's "Admin-only" note does not match the seeded grants — kept
    // permission-driven; the admin can tighten role grants in the Users screen).
    test("sees the Audit nav entry and the trail", async ({ page }) => {
      await page.goto("/en/dashboard");
      await expect(page.getByRole("link", { name: "Audit" })).toBeVisible();
      await page.goto("/en/audit");
      await expect(page.getByRole("cell", { name: "ord.buyer.create" }).first()).toBeVisible();
    });
  });
});

// Review fix (admin-invites wave): the audit page's permission hint reused the USERS
// hint ("You do not have permission to view users."). Every pilot role holds audit.read,
// so no seeded session can reach the branch; the denied branch makes no API call, which
// lets it be driven with a session whose permission list is rewritten.
test.describe("audit screen — permission hint", () => {
  for (const [lang, hint, usersHint] of [
    ["en", "You do not have permission to view the audit log.", "You do not have permission to view users."],
    ["bn", "অডিট লগ দেখার অনুমতি আপনার নেই।", "ব্যবহারকারী দেখার অনুমতি আপনার নেই।"],
  ] as const) {
    test(`without audit.read the ${lang} page names the audit log, not users`, async ({ browser }) => {
      // JWTs carry `perm` as a repeated claim; the decoded object keeps the last one — any
      // single non-audit code leaves the session without audit.read.
      const ctx = await contextWithToken(browser, adminTokenClaims((claims) => (claims.perm = "org.read")));
      const page = await ctx.newPage();
      await page.goto(`/${lang}/audit`);
      await expect(page.getByText(hint)).toBeVisible();
      await expect(page.getByText(usersHint)).toHaveCount(0);
      await expect(page.getByRole("cell", { name: "ord.buyer.create" })).toHaveCount(0);
      await ctx.close();
    });
  }
});

test.describe.serial("facilities screens", () => {
  test.use({ storageState: STATE_FILE });

  test("nav link lists the seeded facility and opens its detail", async ({ page }) => {
    await page.goto("/en/dashboard");
    await page.getByRole("link", { name: "Facilities" }).click();
    await page.waitForURL("**/en/facilities");
    await expect(page.getByRole("heading", { name: "Facilities", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "FAC-01" })).toBeVisible();
    await page.getByRole("link", { name: "FAC-01" }).click();
    await page.waitForURL("**/en/facilities/*");
    // Definition-list scoping: the list table behind the soft nav shows the same strings.
    await expect(page.getByRole("definition").filter({ hasText: "Asia/Dhaka" })).toBeVisible();
    await expect(page.getByRole("definition").filter({ hasText: "TeamzLab Demo Facility" })).toBeVisible();
  });

  test("bn facilities pages render Bangla labels with Latin codes", async ({ page }) => {
    await page.goto("/bn/facilities");
    await expect(page.getByRole("heading", { name: "ফ্যাক্টরি", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "FAC-01" })).toBeVisible();
  });
});

test.describe.serial("sampling screens", () => {
  test.use({ storageState: MERCH_STATE });

  test("nav link lists the seeded round", async ({ page }) => {
    await page.goto("/en/dashboard");
    await expect(page.getByRole("link", { name: "Sampling" })).toBeVisible();
    await page.getByRole("link", { name: "Sampling" }).click();
    await page.waitForURL("**/en/sampling");
    await expect(page.getByRole("heading", { name: "Sampling rounds", level: 1 })).toBeVisible();
    // Demo seed: SMP-001, Fit round, Sent status (R-SMP-6).
    await expect(page.getByRole("cell", { name: "SMP-001" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "Fit", exact: true })).toBeVisible();
    // R-FE-5: the Sent badge carries the dict label (warning tint pinned by the screenshots sweep).
    await expect(page.getByText("Sent", { exact: true })).toBeVisible();
    // Merchandiser holds smp.round.create — the New affordance shows.
    await expect(page.getByRole("link", { name: "New sampling round" })).toBeVisible();
  });

  test("bn sampling page renders Bangla labels with Latin codes", async ({ page }) => {
    await page.goto("/bn/sampling");
    await expect(page.getByRole("heading", { name: "স্যাম্পলিং রাউন্ড", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "SMP-001" })).toBeVisible();
    // status.sent + roundTypes.fit — Bangla labels, Latin code cell.
    await expect(page.getByText("পাঠানো হয়েছে", { exact: true })).toBeVisible();
    await expect(page.getByText("ফিট", { exact: true })).toBeVisible();
  });

  test("create form round-trips: submit lands on detail URL and lists the round", async ({ page }) => {
    const code = `SMP-E2E-${Date.now()}`;
    await page.goto("/en/sampling/new");
    await expect(page.getByRole("heading", { name: "New sampling round", level: 1 })).toBeVisible();
    // Approved-only options from GET /pdm/styles ({style.code} · v{n}); demo seed has STY-001 · v1.
    await page.getByLabel("Round no.").fill(code);
    await pickCombobox(page.getByLabel("Approved style version"), "STY-001 · v1");
    await pickCombobox(page.getByLabel("Round type"), "Fit");
    await page.getByLabel("Notes").fill("screens spec round");
    await page.getByRole("button", { name: "Create sampling round" }).click();
    // The detail page itself lands with Task 4 — the URL shape is the contract here.
    await page.waitForURL(/\/en\/sampling\/[0-9a-f-]{36}/);
    await page.goto("/en/sampling");
    await expect(page.getByRole("cell", { name: code })).toBeVisible();
  });

  test("create form validation: empty roundType shows a field error and stays", async ({ page }) => {
    await page.goto("/en/sampling/new");
    await page.getByLabel("Round no.").fill(`SMP-E2E-${Date.now()}`);
    await pickCombobox(page.getByLabel("Approved style version"), "STY-001 · v1");
    await page.getByRole("button", { name: "Create sampling round" }).click();
    // noValidate form; the server is the validator — VALIDATION_FAILED lands under the input.
    await expect(page.locator("#sampling-round-type-error")).toBeVisible();
    await expect(page).toHaveURL(/\/en\/sampling\/new$/);
  });

  test("lifecycle: merchandiser creates + sends; Sent shows disabled decisions with hints (Task 4)", async ({ page }) => {
    const code = `SMP-LC1-${Date.now()}`;
    await page.goto("/en/sampling/new");
    await page.getByRole("status").waitFor({ state: "hidden" });
    // Binding-level guard: an unselected version lands as a per-field error —
    // a JSON bind failure never reaches the service's VALIDATION_FAILED.
    await page.getByRole("button", { name: "Create sampling round" }).click();
    await expect(page.locator("#sampling-style-version-error")).toBeVisible();
    await expect(page).toHaveURL(/\/en\/sampling\/new$/);
    await page.getByLabel("Round no.").fill(code);
    await pickCombobox(page.getByLabel("Approved style version"), "STY-001 · v1");
    await pickCombobox(page.getByLabel("Round type"), "Fit");
    await page.getByRole("button", { name: "Create sampling round" }).click();
    await page.waitForURL(/\/en\/sampling\/[0-9a-f-]{36}/);
    smpSentId = page.url().split("/").pop() ?? "";
    // Draft detail: Send is the only action and the merchandiser may send it.
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByRole("button", { name: "Send to buyer" })).toBeEnabled();
    await page.getByRole("button", { name: "Send to buyer" }).click();
    // The server action redirects back: badge flips to Sent, decisions appear —
    // disabled with the title hint (merchandiser has no smp.round.approve).
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Sent", { exact: true })).toBeVisible();
    const approve = page.getByRole("button", { name: "Approve" });
    await expect(approve).toBeDisabled();
    await expect(approve).toHaveAttribute("title", /permission/i);
    await expect(page.getByRole("button", { name: "Reject" })).toBeDisabled();
    await expect(page.getByRole("button", { name: "Reject" })).toHaveAttribute("title", /permission/i);
  });


  test("lifecycle: merchandiser prepares the reject + left-Sent fixtures (Task 4)", async ({ page }) => {
    // LC2 is the reject-journey fixture; LC3 stays Sent as the screenshots and
    // a11y fixture (rerunnability: every suite run leaves a Sent round behind).
    const lc2 = `SMP-LC2-${Date.now()}`;
    const lc3 = `SMP-LC3-${Date.now()}`;
    for (const [slot, code] of [["smpRejectId", lc2], ["smpLeftSentId", lc3]] as const) {
      await page.goto("/en/sampling/new");
      await page.getByRole("status").waitFor({ state: "hidden" });
      await page.getByLabel("Round no.").fill(code);
      await pickCombobox(page.getByLabel("Approved style version"), "STY-001 · v1");
      await pickCombobox(page.getByLabel("Round type"), "Fit");
      await page.getByRole("button", { name: "Create sampling round" }).click();
      await page.waitForURL(/\/en\/sampling\/[0-9a-f-]{36}/);
      if (slot === "smpRejectId") smpRejectId = page.url().split("/").pop() ?? "";
      else smpLeftSentId = page.url().split("/").pop() ?? "";
      // The fixtures must land Sent: decisions render only on a Sent round, so
      // a Draft fixture leaves the approver journeys with no Reject trigger.
      await page.getByRole("button", { name: "Send to buyer" }).click();
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByText("Sent", { exact: true })).toBeVisible();
    }
  });
});

// Task 4 decision journeys as the second decision-maker: the approver holds
// smp.round.approve but no smp.round.edit/create — the rounds come from the
// merchandiser probes above (maker-checker is OFF in the demo seed, so the
// same-user approve attempt is covered by the branch, not live).
test.describe.serial("sampling decisions (approver, Task 4)", () => {
  test.use({ storageState: APPROVER_STATE });

  test("approver approves the Sent round: confirm panel, badge flips, actions gone", async ({ page }) => {
    await page.goto(`/en/sampling/${smpSentId}`);
    await expect(page.getByRole("status")).toBeHidden();
    const approve = page.getByRole("button", { name: "Approve" });
    await expect(approve).toBeEnabled();
    await approve.click();
    await expect(page.getByText("Approve this sampling round?")).toBeVisible();
    // Confirm inside the panel: the redirect flips the badge to Approved and
    // removes the whole decision section (Approved renders no actions).
    await page.getByRole("alertdialog").getByRole("button", { name: "Approve" }).click();
    await page.waitForURL(/\/en\/sampling\/[0-9a-f-]{36}/);
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Approved", { exact: true })).toBeVisible();
    await expect(page.getByRole("button", { name: "Approve" })).toHaveCount(0);
    await expect(page.getByRole("button", { name: "Reject" })).toHaveCount(0);
  });

  test("reject journey: empty reason blocked, reason lands as the callout", async ({ page }) => {
    await page.goto(`/en/sampling/${smpRejectId}`);
    await expect(page.getByRole("status")).toBeHidden();
    await page.getByRole("button", { name: "Reject" }).click();
    const panel = page.getByRole("alertdialog");
    await expect(panel).toBeVisible();
    // Client-side required: an empty submit never leaves the panel.
    await panel.getByRole("button", { name: "Reject" }).click();
    await expect(page.getByText("A reject reason is required.")).toBeVisible();
    await expect(panel).toBeVisible();
    // With a reason the panel action redirects: badge flips to Rejected and
    // the reason callout shows the typed text prominently (error tint).
    await page.getByRole("textbox", { name: "Reject reason" }).fill("Buyer asked to redo the proto.");
    await panel.getByRole("button", { name: "Reject" }).click();
    await page.waitForURL(/\/en\/sampling\/[0-9a-f-]{36}/);
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Rejected", { exact: true })).toBeVisible();
    await expect(page.getByText("Buyer asked to redo the proto.")).toBeVisible();
  });

  test("reject panel Escape unwinds and restores the triggers (co-open discipline)", async ({ page }) => {
    await page.goto(`/en/sampling/${smpLeftSentId}`);
    await expect(page.getByRole("status")).toBeHidden();
    await page.getByRole("button", { name: "Reject" }).click();
    const panel = page.getByRole("alertdialog");
    await expect(panel).toBeVisible();
    // Focus containment: Shift+Tab from the textarea must stay inside the
    // dialog (the trap list must cover inputs, not just buttons).
    await page.keyboard.press("Shift+Tab");
    const leaked = await page.evaluate(() => !document.activeElement?.closest('[role="alertdialog"]'));
    expect(leaked).toBe(false);
    await page.keyboard.press("Escape");
    await expect(panel).toHaveCount(0);
    await expect(page.getByRole("button", { name: "Reject" })).toBeVisible();
    await expect(page.getByRole("button", { name: "Reject" })).toBeEnabled();
    await expect(page).toHaveURL(new RegExp(smpLeftSentId));
  });
});

// Production wave-2 probes (Tasks 7–9): the merchandiser holds eng.order.create
// but no eng.order.release; the approver holds eng.order.release. Maker-checker
// is OFF in the demo seed — the same-user release attempt is covered by the
// action's branch, not live (mirrors the sampling decisions note).
test.describe.serial("production screens", () => {
  test.use({ storageState: MERCH_STATE });

  test("nav link lists the seeded order", async ({ page }) => {
    await page.goto("/en/dashboard");
    await expect(page.getByRole("link", { name: "Production" })).toBeVisible();
    await page.getByRole("link", { name: "Production" }).click();
    await page.waitForURL("**/en/production");
    await expect(page.getByRole("heading", { name: "Production orders", level: 1 })).toBeVisible();
    // Demo seed: PRO-001, Released. Read from its own row: production-bom.spec.ts releases a second
    // order before this file runs, so the status word alone is no longer unique on the page.
    const pro001 = page.getByRole("row").filter({ has: page.getByRole("cell", { name: "PRO-001", exact: true }) });
    await expect(pro001.getByRole("cell", { name: "PRO-001", exact: true })).toBeVisible();
    await expect(pro001.getByText("Released", { exact: true })).toBeVisible();
    // Merchandiser holds eng.order.create — the New affordance shows.
    await expect(page.getByRole("link", { name: "New production order" })).toBeVisible();
  });

  test("bn production page renders Bangla labels with Latin codes", async ({ page }) => {
    await page.goto("/bn/production");
    await expect(page.getByRole("heading", { name: "প্রোডাকশন অর্ডার", level: 1 })).toBeVisible();
    const pro001 = page.getByRole("row").filter({ has: page.getByRole("cell", { name: "PRO-001", exact: true }) });
    await expect(pro001.getByRole("cell", { name: "PRO-001", exact: true })).toBeVisible();
    await expect(pro001.getByText("প্রকাশিত", { exact: true })).toBeVisible();
  });

  test("create: qty-0 and due-before-order field errors pinned, then a Draft order", async ({ page }) => {
    await page.goto("/en/production/new");
    await page.getByRole("status").waitFor({ state: "hidden" });
    // Binding-level guard: unselected version / empty dates land per-field —
    // a JSON bind failure never reaches the service's VALIDATION_FAILED.
    await page.getByLabel("Planned qty").fill("120");
    await page.getByRole("button", { name: "Create production order" }).click();
    await expect(page.locator("#production-style-version-error")).toBeVisible();
    await expect(page.locator("#production-order-date-error")).toBeVisible();
    await expect(page.locator("#production-due-date-error")).toBeVisible();
    await expect(page).toHaveURL(/\/en\/production\/new$/);
    await page.getByLabel("Order no.").fill(`PRO-LC1-${Date.now()}`);
    await pickCombobox(page.getByLabel("Approved style version"), "STY-001 · v1");
    await page.getByLabel("Planned qty").fill("0");
    await page.getByLabel("Order date").fill("2026-12-01");
    await page.getByLabel("Due date").fill("2026-11-01");
    await page.getByRole("button", { name: "Create production order" }).click();
    // Server-side VALIDATION_FAILED lands per-field under both inputs.
    await expect(page.locator("#production-planned-qty-error")).toBeVisible();
    await expect(page.locator("#production-due-date-error")).toBeVisible();
    await expect(page).toHaveURL(/\/en\/production\/new$/);
    await page.getByLabel("Planned qty").fill("120");
    await page.getByLabel("Due date").fill("2026-12-15");
    await page.getByRole("button", { name: "Create production order" }).click();
    await page.waitForURL(/\/en\/production\/[0-9a-f-]{36}/);
    engDraftId = page.url().split("/").pop() ?? "";
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Draft", { exact: true })).toBeVisible();
    // Merchandiser holds no eng.order.release — Release disabled with the title hint.
    const release = page.getByRole("button", { name: "Release" });
    await expect(release).toBeDisabled();
    await expect(release).toHaveAttribute("title", /permission/i);
  });
});

test.describe.serial("production decisions (approver, Task 9)", () => {
  test.use({ storageState: APPROVER_STATE });

  test("approver releases the Draft: confirm panel, badge flips, actions gone", async ({ page }) => {
    await page.goto(`/en/production/${engDraftId}`);
    await expect(page.getByRole("status")).toBeHidden();
    const release = page.getByRole("button", { name: "Release" });
    await expect(release).toBeEnabled();
    await release.click();
    await expect(page.getByText("Release this production order?")).toBeVisible();
    // Confirm inside the panel: the redirect flips the badge to Released and
    // removes the action section (Released renders no actions).
    await page.getByRole("alertdialog").getByRole("button", { name: "Release" }).click();
    await page.waitForURL(/\/en\/production\/[0-9a-f-]{36}/);
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Released", { exact: true })).toBeVisible();
    await expect(page.getByRole("button", { name: "Release" })).toHaveCount(0);
  });
});

// Shipment wave-3 probes (Tasks 12–14): the merchandiser holds
// shp.shipment.create/edit (create + deliver) but no dispatch; the approver
// holds shp.shipment.dispatch but no edit. The plan's SHP-001 deliver journey
// is rerun-unsafe (SHP-001 must stay Dispatched for probes/a11y), so the
// delivery journey runs on the timestamped fixture shipment instead.
test.describe.serial("shipment screens", () => {
  test.use({ storageState: MERCH_STATE });

  test("nav link lists the seeded consignment", async ({ page }) => {
    await page.goto("/en/dashboard");
    await expect(page.getByRole("link", { name: "Shipment" })).toBeVisible();
    await page.getByRole("link", { name: "Shipment" }).click();
    await page.waitForURL("**/en/shipment");
    await expect(page.getByRole("heading", { name: "Shipments", level: 1 })).toBeVisible();
    // Demo seed: SHP-001, Dispatched, against ORD-001.
    await expect(page.getByRole("cell", { name: "SHP-001" })).toBeVisible();
    await expect(page.getByText("Dispatched", { exact: true })).toBeVisible();
    await expect(page.getByRole("link", { name: "New shipment" })).toBeVisible();
  });

  test("bn shipment page renders Bangla labels with Latin codes", async ({ page }) => {
    await page.goto("/bn/shipment");
    await expect(page.getByRole("heading", { name: "শিপমেন্ট", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "SHP-001" })).toBeVisible();
    await expect(page.getByText("প্রেরিত", { exact: true })).toBeVisible();
  });

  test("create: cartons-0 field error pinned, then a Draft consignment", async ({ page }) => {
    await page.goto("/en/shipment/new");
    await page.getByRole("status").waitFor({ state: "hidden" });
    // Binding-level guard: unselected order / fractional cartons / empty date
    // land per-field — none of these reach the service's VALIDATION_FAILED.
    await page.getByLabel("Cartons").fill("12.5");
    await page.getByRole("button", { name: "Create shipment" }).click();
    await expect(page.locator("#shipment-customer-order-error")).toBeVisible();
    await expect(page.locator("#shipment-cartons-error")).toBeVisible();
    await expect(page.locator("#shipment-date-error")).toBeVisible();
    await expect(page).toHaveURL(/\/en\/shipment\/new$/);
    await page.getByLabel("Shipment no.").fill(`SHP-LC1-${Date.now()}`);
    await pickCombobox(page.getByLabel("Confirmed customer order"), "ORD-001");
    await page.getByLabel("Cartons").fill("0");
    await page.getByLabel("Ship date").fill("2026-12-03");
    await page.getByRole("button", { name: "Create shipment" }).click();
    // Server-side VALIDATION_FAILED lands the per-field error under cartons.
    await expect(page.locator("#shipment-cartons-error")).toBeVisible();
    await expect(page).toHaveURL(/\/en\/shipment\/new$/);
    await page.getByLabel("Cartons").fill("12");
    await page.getByRole("button", { name: "Create shipment" }).click();
    await page.waitForURL(/\/en\/shipment\/[0-9a-f-]{36}/);
    shpShipmentId = page.url().split("/").pop() ?? "";
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Draft", { exact: true })).toBeVisible();
    // Merchandiser holds no shp.shipment.dispatch — Dispatch disabled with the
    // title hint; a Draft shows no deliver control at all (state-gated).
    const dispatch = page.getByRole("button", { name: "Dispatch" });
    await expect(dispatch).toBeDisabled();
    await expect(dispatch).toHaveAttribute("title", /permission/i);
    await expect(page.getByRole("button", { name: "Confirm delivery" })).toHaveCount(0);
  });
});

test.describe.serial("shipment decisions (approver, Task 14)", () => {
  test.use({ storageState: APPROVER_STATE });

  test("approver dispatches the Draft: confirm panel, badge flips, deliver waits on edit", async ({ page }) => {
    await page.goto(`/en/shipment/${shpShipmentId}`);
    await expect(page.getByRole("status")).toBeHidden();
    const dispatch = page.getByRole("button", { name: "Dispatch" });
    await expect(dispatch).toBeEnabled();
    await dispatch.click();
    await expect(page.getByText("Dispatch this shipment?")).toBeVisible();
    await page.getByRole("alertdialog").getByRole("button", { name: "Dispatch" }).click();
    await page.waitForURL(/\/en\/shipment\/[0-9a-f-]{36}/);
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Dispatched", { exact: true })).toBeVisible();
    await expect(page.getByRole("button", { name: "Dispatch" })).toHaveCount(0);
    // Perms computed independently: the approver dispatches but holds no
    // shp.shipment.edit — deliver renders disabled with the hint.
    const deliver = page.getByRole("button", { name: "Confirm delivery" });
    await expect(deliver).toBeDisabled();
    await expect(deliver).toHaveAttribute("title", /permission/i);
  });
});

test.describe.serial("shipment delivery (merchandiser, Task 14)", () => {
  test.use({ storageState: MERCH_STATE });

  test("merchandiser confirms delivery: plain button + hint, badge flips, actions gone", async ({ page }) => {
    await page.goto(`/en/shipment/${shpShipmentId}`);
    await expect(page.getByRole("status")).toBeHidden();
    const deliver = page.getByRole("button", { name: "Confirm delivery" });
    await expect(deliver).toBeEnabled();
    await expect(page.getByText("The warehouse confirms receipt — delivery finalizes the shipment.")).toBeVisible();
    await deliver.click();
    await page.waitForURL(/\/en\/shipment\/[0-9a-f-]{36}/);
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Delivered", { exact: true })).toBeVisible();
    await expect(page.getByRole("button", { name: "Dispatch" })).toHaveCount(0);
    await expect(page.getByRole("button", { name: "Confirm delivery" })).toHaveCount(0);
  });
});

// ── onboarding: signup + cross-tenant picker (plan 2026-12-01-onboarding-provisioning, Task 7) ──
// Fresh contexts on purpose: signup and the ambiguity picker are signed-OUT journeys. The
// timestamped email makes the two signups the ONLY candidates at login — a genuine 2-option picker.
test.describe.serial("onboarding: signup + tenant picker", () => {
  const password = "E2eSignup#123";
  const email = `owner-${Date.now()}@acme.test`;

  async function signupWorkspace(page: Page, workspace: string) {
    await page.goto("/en/signup");
    await page.getByLabel("Workspace name").fill(workspace);
    await page.getByLabel("Email").fill(email);
    await page.getByLabel("Password", { exact: true }).fill(password);
    await page.getByLabel("Confirm password").fill(password);
    await page.getByRole("button", { name: "Create workspace" }).click();
    // Task 6: signup success shows the one-time verifyUrl banner; Continue enters the app.
    await expect(page.getByRole("status")).toBeVisible();
    await page.getByRole("button", { name: "Continue to dashboard" }).click();
    // Landing on the session-gated dashboard IS the cookie-survival proof (Review Focus 4).
    await page.waitForURL("**/en/dashboard");
    await expect(page.getByRole("status")).toBeHidden();
  }

  test("signup provisions a workspace and lands signed-in on the dashboard", async ({ page }) => {
    await signupWorkspace(page, "E2E Wave Apparel");
    // The fresh admin's identity: display name is the email prefix, tenant is the new workspace.
    await page.goto("/en/account");
    await expect(page.getByRole("definition").filter({ hasText: email })).toBeVisible();
    await expect(page.getByRole("definition").filter({ hasText: "E2E Wave Apparel" })).toBeVisible();
  });

  test("second signup with the same email provisions a second workspace", async ({ page }) => {
    await signupWorkspace(page, "E2E Wave Two");
  });

  test("cross-tenant login renders the picker and the chosen tenant wins", async ({ page }) => {
    await page.goto("/en/login");
    await page.getByLabel("Email").fill(email);
    await page.getByLabel("Password").fill(password);
    await page.getByRole("button", { name: "Sign in" }).click();

    // Ambiguity is a 200 DATA answer: the picker lists ONLY the verified candidates' tenants.
    await expect(page.getByText("Choose a workspace")).toBeVisible();
    await expect(page.getByRole("radio")).toHaveCount(2);
    await page.getByRole("radio", { name: "E2E Wave Two" }).check();
    await page.getByRole("button", { name: "Continue" }).click();

    await page.waitForURL("**/en/dashboard");
    await page.goto("/en/account");
    await expect(page.getByRole("definition").filter({ hasText: "E2E Wave Two" })).toBeVisible();
  });
});

// ── review fix round (admin-invites wave): signup failure paths ──
// The form used to read the response body twice — the second read rejected, so every
// failed signup collapsed into the generic banner and the per-field / network messages
// were dead code. Fresh contexts on purpose: signup is a signed-out journey.
test.describe("signup failure paths", () => {
  test.use({ storageState: { cookies: [], origins: [] } });

  test("a server-rejected signup shows the specific field error, not the generic banner", async ({
    page,
  }) => {
    await page.goto("/en/signup");
    await page.getByLabel("Workspace name").fill("E2E Rejected Signup");
    await page.getByLabel("Email").fill("not-an-email");
    await page.getByLabel("Password", { exact: true }).fill("E2eSignup#123");
    await page.getByLabel("Confirm password").fill("E2eSignup#123");
    await page.getByRole("button", { name: "Create workspace" }).click();

    // Server rule (ProvisioningService): the email must match an email pattern. The
    // attempt fails validation before any store traffic — no workspace is created.
    await expect(page.locator("#signup-email-error")).toHaveText("Enter a valid email address.");
    await expect(page.getByLabel("Email")).toHaveAttribute("aria-invalid", "true");
    await expect(page.getByLabel("Email")).toHaveAttribute("aria-describedby", "signup-email-error");
    // No banner of either kind, and the typed values survive the failure.
    await expect(pageAlerts(page)).toHaveCount(0);
    await expect(page.getByRole("status")).toHaveCount(0);
    await expect(page.getByLabel("Workspace name")).toHaveValue("E2E Rejected Signup");
    await expect(page.getByLabel("Email")).toHaveValue("not-an-email");
    await expect(page.getByRole("button", { name: "Create workspace" })).toBeEnabled();
  });

  test("an unreachable signup service shows the network banner", async ({ page }) => {
    await page.route("**/api/auth/signup", (route) =>
      route.fulfill({
        status: 502,
        contentType: "application/json",
        body: '{"code":"NETWORK"}',
      }),
    );
    await page.goto("/en/signup");
    await page.getByLabel("Workspace name").fill("E2E Offline Signup");
    await page.getByLabel("Email").fill("offline@acme.test");
    await page.getByLabel("Password", { exact: true }).fill("E2eSignup#123");
    await page.getByLabel("Confirm password").fill("E2eSignup#123");
    await page.getByRole("button", { name: "Create workspace" }).click();

    await expect(pageAlerts(page)).toHaveText(
      "Cannot reach the authentication service. Please try again.",
    );
    await expect(page.locator("#signup-email-error")).toHaveCount(0);
  });
});

// ── costing screens (costing plan Task 5), mirroring the production probes ──
// The merchandiser holds cst.costing.read/create/edit but not approve; the approver
// holds read + approve but not create. Demo seed: CST-001, Submitted (R-CST-7).
test.describe.serial("costing screens", () => {
  test.use({ storageState: MERCH_STATE });

  test("nav link lists the seeded sheet", async ({ page }) => {
    await page.goto("/en/dashboard");
    await expect(page.getByRole("link", { name: "Costing" })).toBeVisible();
    await page.getByRole("link", { name: "Costing" }).click();
    await page.waitForURL("**/en/costing");
    await expect(page.getByRole("heading", { name: "Cost sheets", level: 1 })).toBeVisible();
    // Demo seed: CST-001 against STY-001 · v1, Submitted status.
    await expect(page.getByRole("cell", { name: "CST-001" })).toBeVisible();
    await expect(page.getByText("Submitted", { exact: true })).toBeVisible();
    // Merchandiser holds cst.costing.create — the New affordance shows.
    await expect(page.getByRole("link", { name: "New costing" })).toBeVisible();
  });

  test("bn costing page renders Bangla labels with the Latin code", async ({ page }) => {
    await page.goto("/bn/costing");
    await expect(page.getByRole("heading", { name: "কস্ট শিট", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "CST-001" })).toBeVisible();
    // status.submitted — Bangla label, Latin code cell.
    await expect(page.getByText("জমা দেওয়া", { exact: true })).toBeVisible();
  });

  test("create form: live totals carry the stored precision; unselected version lands a field error", async ({
    page,
  }) => {
    await page.goto("/en/costing/new");
    await page.getByRole("status").waitFor({ state: "hidden" });
    await page.locator("#costing-code").fill(`CST-E2E-VAL-${Date.now()}`);

    // Live preview mirrors the server's decimal math at the precision it stores
    // (numeric(18,4) line amounts): 0.35 × 4.50 = 1.575 and 12.5 × 0.12 = 1.5 make a
    // direct cost of 3.075 — the quote is chosen against the very total the floor
    // guard will compare it with, not a 2-dp rounding of it.
    await pickCombobox(page.locator("#costing-line-0-material"), "Cotton single jersey 180 gsm (RM-FAB-01)");
    await pickCombobox(page.locator("#costing-line-0-uom"), "Kilogram (KG)");
    await page.locator("#costing-line-0-qty").fill("0.35");
    await page.locator("#costing-line-0-rate").fill("4.5");
    await page.getByRole("button", { name: "Add line" }).click();
    await pickCombobox(page.locator("#costing-line-1-head"), "Labor");
    await page.locator("#costing-line-1-sam").fill("12.5");
    await page.locator("#costing-line-1-rate").fill("0.12");
    await page.locator("#costing-overhead").fill("8");
    await page.locator("#costing-commission").fill("5");
    await page.locator("#costing-quoted").fill("6.5");
    const preview = page.getByRole("definition");
    await expect(preview.filter({ hasText: /^USD 3\.075$/ })).toHaveCount(1); // direct
    await expect(preview.filter({ hasText: /^USD 0\.15375$/ })).toHaveCount(1); // commission (5%)
    await expect(preview.filter({ hasText: /^USD 3\.47475$/ })).toHaveCount(1); // total
    await expect(preview.filter({ hasText: /^USD 3\.02525$/ })).toHaveCount(1); // margin

    // noValidate form. An unselected style version never reaches the server's
    // VALIDATION_FAILED — the empty Guid fails the JSON bind as a bare 400 — so the
    // action's binding backstop must land it as the per-field error (it used to collapse
    // into the generic banner), and the sheet no. survives the failed submit.
    await page.getByRole("button", { name: "Create cost sheet" }).click();
    await expect(page.locator("#costing-style-version-error")).toHaveText("Required.");
    await expect(pageAlerts(page)).toHaveCount(0);
    await expect(page.locator("#costing-style-version")).toHaveAttribute("aria-invalid", "true");
    await expect(page.locator("#costing-style-version")).toHaveAttribute(
      "aria-describedby",
      "costing-style-version-error",
    );
    await expect(page).toHaveURL(/\/en\/costing\/new$/);
    await expect(page.locator("#costing-code")).toHaveValue(/CST-E2E-VAL-/);
  });

  test("on the Submitted demo sheet Approve is disabled with the permission title", async ({ page }) => {
    const sheets = await envelope<{ id: string; code: string }[]>(await apiGet("/cst/cost-sheets?pageSize=100"));
    await page.goto(`/en/costing/${sheets.find((s) => s.code === "CST-001")!.id}`);
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Submitted", { exact: true })).toBeVisible();
    // Merchandiser holds no cst.costing.approve — Approve disabled with the title hint.
    const approve = page.getByRole("button", { name: "Approve" });
    await expect(approve).toBeDisabled();
    await expect(approve).toHaveAttribute("title", /permission/i);
    await expect(page.getByRole("alertdialog")).toHaveCount(0);
  });
});

test.describe("costing screens — role gating", () => {
  test.describe("as approver", () => {
    test.use({ storageState: APPROVER_STATE });

    test("sees the list but no create affordance; /new is a permission notice without Retry", async ({
      page,
    }) => {
      await page.goto("/en/costing");
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("cell", { name: "CST-001" })).toBeVisible();
      await expect(page.getByRole("link", { name: "New costing" })).toBeHidden();

      // Direct URL: a notice, never a doomed form — and no Retry, which cannot help.
      await page.goto("/en/costing/new");
      await expect(page.getByRole("status")).toBeHidden();
      await expect(pageAlerts(page)).toHaveText("You do not have permission to create a cost sheet.");
      await expect(page.getByRole("link", { name: "Retry" })).toHaveCount(0);
      await expect(page.locator("#costing-code")).toHaveCount(0);
    });
  });
});

// Detail-page contract (admin). Rounding money to 2 dp contradicted the exact-decimal
// quote-floor guard: a total of 5.01155 displayed as "USD 5.01" next to a rejected quote
// of 5.01. Lines and computed totals now render at their stored precision, trimmed.
test.describe.serial("costing detail", () => {
  test.use({ storageState: STATE_FILE });

  async function gotoDemoSheet(page: Page): Promise<void> {
    const sheets = await envelope<{ id: string; code: string }[]>(await apiGet("/cst/cost-sheets?pageSize=100"));
    await page.goto(`/en/costing/${sheets.find((s) => s.code === "CST-001")!.id}`);
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByRole("heading", { name: "CST-001", level: 1 })).toBeVisible();
  }

  test("Submitted sheet: the actions section is named for the action it offers", async ({ page }) => {
    await gotoDemoSheet(page);
    await expect(page.getByRole("region", { name: "Approve", exact: true })).toBeVisible();
    await expect(page.getByRole("region", { name: "Submit for approval", exact: true })).toHaveCount(0);
    await expect(page.getByRole("button", { name: "Approve" })).toBeEnabled();
  });

  test("lines and totals render at full precision, a Labor line shows its description", async ({ page }) => {
    await gotoDemoSheet(page);
    // Demo seed numbers (R-CST-5): consumption × rate carries 3–4 decimals — never rounded.
    const fabric = page.getByRole("row").filter({ hasText: "Cotton single jersey 180 gsm" });
    await expect(fabric.getByRole("cell", { name: "4.5", exact: true })).toBeVisible();
    await expect(fabric.getByRole("cell", { name: "USD 1.512", exact: true })).toBeVisible();
    // 0.021 × 3.00 — a real cost a 2-dp cell reported as "USD 0.06".
    const thread = page.getByRole("row").filter({ hasText: "Polyester spun thread 120" });
    await expect(thread.getByRole("cell", { name: "USD 0.063", exact: true })).toBeVisible();
    // The Labor line carries a description the table used to drop; SAM keeps its own column.
    const labor = page.getByRole("row").filter({ hasText: "Cutting & sewing SAM" });
    await expect(labor.getByRole("cell", { name: "Cutting & sewing SAM", exact: true })).toBeVisible();
    await expect(labor.getByRole("cell", { name: "18", exact: true })).toBeVisible();
    await expect(labor.getByRole("cell", { name: "USD 2.16", exact: true })).toBeVisible();
    // The totals the floor guard compares: exact, trailing zeros trimmed. (dt/dd pairs
    // are located by their term — a dd is not named by its dt.)
    const totals = page.getByRole("region", { name: "Totals" });
    const total = (term: string) => totals.locator("dl > div").filter({ hasText: term }).getByRole("definition");
    await expect(total("Total cost")).toHaveText("USD 5.01155");
    await expect(total("Margin")).toHaveText("USD 1.48845");
    await expect(total("Quoted price")).toHaveText("USD 6.50");
    // Percentages share the one formatter.
    const facts = page.locator("dl > div").filter({ hasText: "Overhead %" });
    await expect(facts.getByRole("definition")).toHaveText("8.00%");
  });

  test("Approved sheet renders no actions card", async ({ page }) => {
    const sheets = await envelope<{ id: string; code: string }[]>(await apiGet("/cst/cost-sheets?pageSize=100"));
    const approved = sheets.find((s) => s.code === "CST-E2E-01");
    test.skip(!approved, "CST-E2E-01 comes from flow.spec.ts — run the full suite");
    await page.goto(`/en/costing/${approved!.id}`);
    await expect(page.getByRole("status")).toBeHidden();
    await expect(page.getByText("Approved", { exact: true })).toBeVisible();
    // Final state: an empty bordered card with nothing to do helps nobody.
    await expect(page.getByRole("region", { name: "Submit for approval", exact: true })).toHaveCount(0);
    await expect(page.getByRole("region", { name: "Approve", exact: true })).toHaveCount(0);
    await expect(page.getByRole("button", { name: /Approve|Submit for approval/ })).toHaveCount(0);
  });
});
