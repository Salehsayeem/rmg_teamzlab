import { expect, test, type Page } from "@playwright/test";
import { apiGet, apiPost, envelope, expectOk, pickCombobox, saveStateTourDismissed, STATE_FILE } from "./harness";

/**
 * T23 full pilot journey against the scratch DB (fresh per run, spec §8 demo
 * dataset seeded): login → create buyer → style 2×2 → approve → BOM line →
 * release → order capture → confirm → cost sheet (create, submit, approve) →
 * dashboard shows Confirmed — plus the bn locale probe (Bangla labels with
 * Latin codes, review focus #4) and the wave-3 bare-root pin (/, /en, /bn all
 * land on /{lang}/dashboard signed-in). Serial by
 * design: each step feeds the next; the first UI login saves the storage state
 * every later step reuses (one login run-wide — the limiter allows 10/min/IP).
 */

const ADMIN = { email: "admin@tzl.demo", password: "Admin#12345" };
const BUYER = { code: "BUY-E2E-01", name: "E2E Buyer Ltd", country: "BD", currency: "USD" };
const STYLE = { code: "STY-E2E-01", name: "E2E Polo Shirt", colors: ["RED", "BLUE"], sizes: ["S", "M"] };
const ORDER = { code: "ORD-E2E-01", po: "PO-E2E-01", currency: "USD", date: "2026-12-01", ship: "2027-01-15" };
const COSTING = { code: "CST-E2E-01", quoted: "6.5" };

// State carried down the serial chain (workers: 1, declaration order).
let styleId = "";

async function idFromUrl(page: Page): Promise<string> {
  await page.waitForURL(/\/[a-z]{2}\/[^/]+\/[0-9a-f-]{36}$/);
  return new URL(page.url()).pathname.split("/").pop()!;
}

test.describe("pilot journey", () => {
  test.describe.serial("signed-in journey", () => {
    test("login via UI reaches the dashboard", async ({ page }) => {
      await page.goto("/en/login");
      await page.getByLabel("Email").fill(ADMIN.email);
      await page.getByLabel("Password").fill(ADMIN.password);
      await page.getByRole("button", { name: "Sign in" }).click();

      await page.waitForURL("**/en/dashboard");
      // Streaming tiles settle: the skeleton goes away once the reads land.
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
      await expect(page.getByRole("heading", { name: "Recent orders" })).toBeVisible();
      // The seeded demo order is visible right after login.
      await expect(page.getByRole("cell", { name: "ORD-001" })).toBeVisible();

      // R-TW-3: preset rmg-tour-done so the wizard never overlays these pages.
      await saveStateTourDismissed(page);
    });

    // Everything after login rides the session the first test saved (one UI
    // login per run — the login limiter allows 10 attempts/min/IP).
    test.describe("as admin", () => {
      test.use({ storageState: STATE_FILE });

      test("create buyer", async ({ page }) => {
        await page.goto("/en/buyers/new");
        // Element ids over label text: the contacts section repeats a "Name" label.
        await page.locator("#buyer-code").fill(BUYER.code);
        await page.locator("#buyer-name").fill(BUYER.name);
        await page.locator("#buyer-country").fill(BUYER.country);
        await page.locator("#buyer-currency").fill(BUYER.currency);
        await page.getByRole("button", { name: "Create buyer" }).click();

        await idFromUrl(page);
        // The code shows twice on the detail page (subtitle + facts definition).
        await expect(page.getByText(BUYER.code).first()).toBeVisible();
      });

      test("create style 2×2 and approve", async ({ page }) => {
        await page.goto("/en/styles/new");
        await page.locator("#style-code").fill(STYLE.code);
        await page.locator("#style-name").fill(STYLE.name);
        await pickCombobox(page.locator("#style-buyer"), `${BUYER.code} — ${BUYER.name}`);
        for (const color of STYLE.colors) {
          await page.getByLabel("Color codes").fill(color);
          await page.getByLabel("Color codes").press("Enter");
        }
        for (const size of STYLE.sizes) {
          await page.getByLabel("Size codes").fill(size);
          await page.getByLabel("Size codes").press("Enter");
        }
        await expect(page.getByText("4 variants")).toBeVisible();
        await page.getByRole("button", { name: "Create style" }).click();

        styleId = await idFromUrl(page);
        await expect(page.getByText(STYLE.code).first()).toBeVisible();

        await page.getByRole("button", { name: "Approve" }).click();
        await expect(page.getByText("Approved").first()).toBeVisible();
      });

      test("create BOM, add line, release", async ({ page }) => {
        await page.goto(`/en/styles/${styleId}/bom`);
        await page.getByRole("button", { name: "Create BOM" }).click();
        // createBom redirects back here with the Draft BOM + add-line panel rendered.
        await expect(page.getByRole("heading", { name: "Add line" })).toBeVisible({ timeout: 15_000 });
        await expect(page.getByText("Draft").first()).toBeVisible();

        // The demo material set is seeded: pick the fabric, KG as its base uom.
        await pickCombobox(page.locator("#bom-material"), "Cotton single jersey 180 gsm (RM-FAB-01)");
        await page.locator("#bom-qty").fill("1.5");
        await pickCombobox(page.locator("#bom-uom"), "Kilogram (KG)");
        await page.getByRole("button", { name: "Add line", exact: true }).click();
        await expect(page.getByRole("cell", { name: "Cotton single jersey 180 gsm" })).toBeVisible();

        await page.getByRole("button", { name: "Release BOM" }).click();
        await page.getByRole("button", { name: "Confirm release" }).click();
        await expect(page.getByText("Released").first()).toBeVisible();
      });

      test("capture order via the orders UI", async ({ page }) => {
        await page.goto("/en/orders/new");
        await page.locator("#order-code").fill(ORDER.code);
        await pickCombobox(page.locator("#order-buyer"), `${BUYER.code} — ${BUYER.name}`);
        await page.locator("#order-po").fill(ORDER.po);
        await page.locator("#order-currency").fill(ORDER.currency);
        await page.locator("#order-date").fill(ORDER.date);
        await pickCombobox(page.locator("#order-line-0-version"), `${STYLE.code} · v1`);
        await page.locator("#order-line-0-price").fill("5.5");
        for (const color of STYLE.colors)
          for (const size of STYLE.sizes)
            await page.getByLabel(`${color} / ${size} Qty`).fill("100");
        await page.getByLabel("Line 1 Ship date 1").fill(ORDER.ship);
        await page.getByLabel("Line 1 Qty 1").fill("400");
        await page.getByRole("button", { name: "Capture order" }).click();

        await page.waitForURL(`**/en/orders/*`);
        await expect(page.getByText(ORDER.code).first()).toBeVisible();
        await expect(page.getByText("Draft").first()).toBeVisible();
      });

      test("confirm order and see Confirmed", async ({ page }) => {
        await page.goto("/en/orders");
        await page.getByRole("row").filter({ hasText: ORDER.code }).getByRole("link").click();

        await page.getByRole("button", { name: "Confirm order" }).click();
        await page
          .locator("form")
          .filter({ hasText: "Confirming locks the order at its current revision" })
          .getByRole("button", { name: "Confirm order" })
          .click();

        await page.waitForURL("**/en/orders/*");
        await expect(page.getByText("Confirmed").first()).toBeVisible();
      });

      // Costing plan Task 5: the journey's style is now Approved with a released BOM —
      // exactly what a cost sheet pins. The form is a controlled component (hidden
      // payload/idempotencyKey inputs), so it is driven through its visible controls.
      test("cost the style, then submit and approve the sheet", async ({ page }) => {
        await page.goto("/en/costing/new");
        await page.getByRole("status").waitFor({ state: "hidden" });
        await page.locator("#costing-code").fill(COSTING.code);
        // Approved-only options ({style.code} · v{n}) from GET /pdm/styles.
        await pickCombobox(page.locator("#costing-style-version"), `${STYLE.code} · v1`);
        await page.locator("#costing-quoted").fill(COSTING.quoted);
        await page.locator("#costing-overhead").fill("8");
        await page.locator("#costing-commission").fill("5");

        // Line 1 opens as a Material line: the seeded fabric, KG as its UoM.
        await pickCombobox(page.locator("#costing-line-0-material"), "Cotton single jersey 180 gsm (RM-FAB-01)");
        await pickCombobox(page.locator("#costing-line-0-uom"), "Kilogram (KG)");
        await page.locator("#costing-line-0-qty").fill("0.35");
        await page.locator("#costing-line-0-rate").fill("4.5");
        // Line 2 is Labor: Add line, then switch its cost head and say what the work is.
        await page.getByRole("button", { name: "Add line" }).click();
        await pickCombobox(page.locator("#costing-line-1-head"), "Labor");
        await page.locator("#costing-line-1-sam").fill("12.5");
        await page.locator("#costing-line-1-rate").fill("0.12");
        await page.locator("#costing-line-1-desc").fill("Sewing SAM");
        await page.getByRole("button", { name: "Create cost sheet" }).click();

        await idFromUrl(page);
        await expect(page.getByRole("heading", { name: COSTING.code, level: 1 })).toBeVisible();
        await expect(page.getByText("STY-E2E-01 · v1").first()).toBeVisible();
        await expect(page.getByText("Draft", { exact: true })).toBeVisible();
        // Both cost heads landed: the Material roll-up line and the Labor line, named.
        await expect(page.getByRole("cell", { name: "Cotton single jersey 180 gsm" })).toBeVisible();
        await expect(page.getByRole("cell", { name: "Sewing SAM", exact: true })).toBeVisible();

        await page.getByRole("button", { name: "Submit for approval" }).click();
        await expect(page.getByText("Submitted", { exact: true })).toBeVisible();

        // Approve is confirmed inside the alertdialog; the redirect lands on the final state.
        await page.getByRole("button", { name: "Approve" }).click();
        await page.getByRole("alertdialog").getByRole("button", { name: "Approve" }).click();
        await expect(page.getByText("Approved", { exact: true })).toBeVisible();
      });

      test("dashboard shows the confirmed order", async ({ page }) => {
        await page.goto("/en/dashboard");
        await expect(page.getByRole("status")).toBeHidden();
        const row = page.getByRole("row").filter({ hasText: ORDER.code });
        await expect(row).toBeVisible();
        await expect(row.getByText("Confirmed")).toBeVisible();
        await expect(page.getByRole("cell", { name: "ORD-001" })).toBeVisible();
      });

      test("bn dashboard renders Bangla labels with Latin business codes", async ({ page }) => {
        await page.goto("/bn/dashboard");
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByRole("heading", { name: "ড্যাশবোর্ড" })).toBeVisible();
        await expect(page.getByRole("heading", { name: "সাম্প্রতিক অর্ডার" })).toBeVisible();
        // Latin codes stay Latin inside the bn layout (review focus #4).
        await expect(page.getByRole("cell", { name: "ORD-001" })).toBeVisible();
        await expect(page.getByRole("row").filter({ hasText: ORDER.code })).toBeVisible();
      });

      // Global search (header box → /{lang}/search?q=): the query lives in the URL, only kinds
      // with a match render a group, and a hit opens the record.
      test("header search finds the journey's records and opens one", async ({ page }) => {
        await page.goto("/en/dashboard");
        const box = page.getByRole("searchbox", { name: "Global search" });
        await box.fill("BUY-E2E");
        await box.press("Enter");
        await page.waitForURL(/\/en\/search\?q=BUY-E2E/);
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByRole("heading", { name: "Search", level: 1 })).toBeVisible();
        const buyers = page.getByRole("region", { name: "Buyers" });
        await expect(buyers.getByRole("link", { name: "BUY-E2E-01" })).toBeVisible();
        await expect(page.getByRole("region", { name: "Styles" })).toHaveCount(0);
        await buyers.getByRole("link", { name: "BUY-E2E-01" }).click();
        await page.waitForURL(/\/en\/buyers\/[0-9a-f-]{36}$/);
        await expect(page.getByText(BUYER.code).first()).toBeVisible();
      });

      test("search spans kinds, enforces the two-character floor, and states an empty result", async ({ page }) => {
        await page.goto("/en/search?q=001");
        await expect(page.getByRole("status")).toBeHidden();
        await expect(
          page.getByRole("region", { name: "Customer orders" }).getByRole("link", { name: "ORD-001" }),
        ).toBeVisible();
        await expect(
          page.getByRole("region", { name: "Styles" }).getByRole("link", { name: "STY-001" }),
        ).toBeVisible();
        await expect(page.getByText('Results for "001"')).toBeVisible();
        await page.goto("/en/search?q=a");
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByText("Type at least 2 characters to search.")).toBeVisible();
        await page.goto("/en/search?q=zz-no-such-record");
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByText('Nothing matches "zz-no-such-record".')).toBeVisible();
      });

      // Wave-3 I-F1 pin, signed in: bare / and the locale roots land on the
      // dashboard ("/" chains (root)/page.tsx → /en → /en/dashboard; /en and
      // /bn go through [lang]/page.tsx) — never a bounce back to login. URL
      // and dashboard heading are both asserted so a login loop can't pass.
      test("bare / and locale roots land on the dashboard", async ({ page }) => {
        for (const [entry, lang] of [
          ["/", "en"],
          ["/en", "en"],
          ["/bn", "bn"],
        ] as const) {
          await page.goto(entry);
          await page.waitForURL(`**/${lang}/dashboard`);
          await expect(page.getByRole("status")).toBeHidden();
          await expect(
            page.getByRole("heading", { name: lang === "bn" ? "ড্যাশবোর্ড" : "Dashboard" }),
          ).toBeVisible();
        }
      });

      // Negative probe on the orders route: a junk id must surface a 404 page,
      // never a 500 (cross-tenant junk behaves as missing). Asserts the app's
      // [lang]/not-found.tsx boundary: localized copy per segment locale.
      test("unknown order id renders localized not-found", async ({ page }) => {
        await page.goto("/en/orders/00000000-0000-0000-0000-000000000000");
        await expect(page.getByRole("heading", { name: "Page not found" })).toBeVisible();
        await page.goto("/bn/orders/00000000-0000-0000-0000-000000000000");
        await expect(page.getByRole("heading", { name: "পৃষ্ঠাটি পাওয়া যায়নি" })).toBeVisible();
      });
    });
  });
});

// API-level pins that complement the UI journey (same scratch DB): the W4
// capture/confirm contract — stale revision conflicts and idempotent replay.
// Ids resolve from the API (not the journey's module state) so the pins stand
// alone even if a worker restart wipes in-memory state.
test.describe("orders API pins", () => {
  async function e2eRefs(): Promise<{ buyerId: string; versionId: string }> {
    const [buyers, styles] = await Promise.all([
      envelope<{ code: string; id: string }[]>(await apiGet("/ord/buyers?pageSize=100")),
      envelope<{ code: string; versions: { id: string; status: string }[] }[]>(await apiGet("/pdm/styles")),
    ]);
    return {
      buyerId: buyers.find((b) => b.code === BUYER.code)!.id,
      versionId: styles.find((s) => s.code === STYLE.code)!.versions[0].id,
    };
  }

  test("confirm replay with the same idempotency key does not double-write", async () => {
    const { buyerId, versionId } = await e2eRefs();

    const res = await apiPost("/ord/customer-orders", {
      code: "ORD-E2E-02",
      buyerId,
      buyerPo: "PO-E2E-02",
      currency: "USD",
      orderDate: "2026-12-20",
      lines: [{ styleVersionId: versionId, price: 4, sizes: [{ colorCode: "RED", sizeCode: "S", qty: 10 }] }],
    });
    await expectOk(res);
    const created = (await (res.json() as Promise<{ data: { id: string; status: string } }>)).data;
    expect(created.status).toBe("Draft");

    const key = crypto.randomUUID();
    const confirm = (id: string) => apiPost(`/ord/customer-orders/${id}/confirm`, { expectedRevision: 1 }, key);

    const first = await confirm(created.id);
    await expectOk(first);
    const firstBody = (await (first.json() as Promise<{ data: { status: string; revision: number } }>)).data;
    expect(firstBody.status).toBe("Confirmed");

    const replay = await confirm(created.id);
    const replayBody = (await (replay.json() as Promise<{ data: { status: string; revision: number } }>)).data;
    expect(replay.status).toBe(first.status);
    expect(replayBody).toEqual(firstBody);
  });

  test("stale revision confirm conflicts with 409", async () => {
    const { buyerId, versionId } = await e2eRefs();
    const res = await apiPost("/ord/customer-orders", {
      code: "ORD-E2E-03",
      buyerId,
      buyerPo: "PO-E2E-03",
      currency: "USD",
      orderDate: "2026-12-21",
      lines: [{ styleVersionId: versionId, price: 4, sizes: [{ colorCode: "BLUE", sizeCode: "M", qty: 5 }] }],
    });
    const created = (await (res.json() as Promise<{ data: { id: string } }>)).data;

    const stale = await apiPost(`/ord/customer-orders/${created.id}/confirm`, { expectedRevision: 99 });
    expect(stale.status).toBe(409);
    const problem = (await stale.json()) as { code?: string };
    expect(problem.code).toBe("ORDER_REVISION_CONFLICT");
  });
});
