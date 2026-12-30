import { expect, test, type Browser, type BrowserContext, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { apiGet, envelope, STATE_FILE } from "./harness";

/** Wave-1 a11y gate (roadmap rider): axe sweep of the new screens in both locales —
 * no Serious/Critical violations under wcag2a/wcag2aa/wcag21aa (incl. contrast). */
const PAGES = [
  "/en/dashboard",
  "/en/buyers",
  "/en/materials",
  "/en/materials/new",
  "/en/users",
  "/en/audit",
  "/en/search?q=001",
  "/en/facilities",
  "/en/account",
  "/en/sampling",
  "/en/sampling/new",
  "/en/production",
  "/en/production/new",
  "/en/shipment",
  "/en/shipment/new",
  "/en/buyers/new",
  "/en/styles/new",
  "/en/orders/new",
  "/en/costing/new",
  "/bn/dashboard",
  "/bn/materials",
  "/bn/users",
  "/bn/audit",
  "/bn/facilities",
  "/bn/account",
  "/bn/search?q=001",
  "/bn/sampling",
  "/bn/sampling/new",
  "/bn/production",
  "/bn/shipment",
  "/en/signup",
  "/bn/signup",
];

test.describe("a11y axe sweep", () => {
  test.use({ storageState: STATE_FILE });

  for (const path of PAGES) {
    test(`no serious/critical violations: ${path}`, async ({ page }) => {
      await page.goto(path);
      await expect(page.getByRole("status")).toBeHidden();
      const results = await new AxeBuilder({ page })
        .withTags(["wcag2a", "wcag2aa", "wcag21aa"])
        .analyze();
      const bad = results.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
      expect(bad.map((v) => `${v.id} (${v.impact}) ×${v.nodes.length}`)).toEqual([]);
    });
  }

  test("no serious/critical violations: /en/sampling/{id} (seeded Sent round)", async ({ page }) => {
    const rounds = await envelope<{ id: string; status: string }[]>(await apiGet("/smp/sampling-rounds?pageSize=100"));
    const sent = rounds.find((r) => r.status === "Sent");
    test.skip(!sent, "a Sent round comes from screens.spec.ts lifecycle probes — run the full suite");
    await page.goto(`/en/sampling/${sent!.id}`);
    await expect(page.getByRole("status")).toBeHidden();
    const results = await new AxeBuilder({ page })
      .withTags(["wcag2a", "wcag2aa", "wcag21aa"])
      .analyze();
    const bad = results.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
    expect(bad.map((v) => `${v.id} (${v.impact}) ×${v.nodes.length}`)).toEqual([]);
  });

  test("no serious/critical violations: /en/production/{id} (seeded Released order)", async ({ page }) => {
    const orders = await envelope<{ id: string; status: string }[]>(await apiGet("/eng/production-orders?pageSize=100"));
    const released = orders.find((o) => o.status === "Released");
    test.skip(!released, "the Released order comes from the demo seed — run the full suite");
    await page.goto(`/en/production/${released!.id}`);
    await expect(page.getByRole("status")).toBeHidden();
    const results = await new AxeBuilder({ page })
      .withTags(["wcag2a", "wcag2aa", "wcag21aa"])
      .analyze();
    const bad = results.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
    expect(bad.map((v) => `${v.id} (${v.impact}) ×${v.nodes.length}`)).toEqual([]);
  });

  test("no serious/critical violations: /en/shipment/{id} (seeded Dispatched consignment)", async ({ page }) => {
    const shipments = await envelope<{ id: string; status: string }[]>(await apiGet("/shp/shipments?pageSize=100"));
    const dispatched = shipments.find((s) => s.status === "Dispatched");
    test.skip(!dispatched, "the Dispatched consignment comes from the demo seed — run the full suite");
    await page.goto(`/en/shipment/${dispatched!.id}`);
    await expect(page.getByRole("status")).toBeHidden();
    const results = await new AxeBuilder({ page })
      .withTags(["wcag2a", "wcag2aa", "wcag21aa"])
      .analyze();
    const bad = results.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
    expect(bad.map((v) => `${v.id} (${v.impact}) ×${v.nodes.length}`)).toEqual([]);
  });

  // The sweep above runs light mode only; the same pages are swept in dark mode too. The house
  // secondary colour sits on the muted surface and on the status tints, the pairs that lose
  // contrast on dark surfaces (2026-12-31: twelve pages measured 3.6–3.8:1 before the dark token
  // moved). Dark comes from the stored `rmg-theme` preference applied before paint — the theme
  // toggle's own path, not a class added after load.
  test.describe("dark mode", () => {
    async function openDark(browser: Browser): Promise<BrowserContext> {
      const ctx = await browser.newContext({ storageState: STATE_FILE });
      await ctx.addInitScript(() => localStorage.setItem("rmg-theme", "dark"));
      return ctx;
    }

    async function assertClean(page: Page): Promise<void> {
      await expect(page.getByRole("status")).toBeHidden();
      const results = await new AxeBuilder({ page })
        .withTags(["wcag2a", "wcag2aa", "wcag21aa"])
        .analyze();
      const bad = results.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
      expect(bad.map((v) => `${v.id} (${v.impact}) ×${v.nodes.length}`)).toEqual([]);
    }

    for (const path of PAGES) {
      test(`no serious/critical violations: ${path}`, async ({ browser }) => {
        const ctx = await openDark(browser);
        const page = await ctx.newPage();
        await page.goto(path);
        await assertClean(page);
        await ctx.close();
      });
    }

    test("no serious/critical violations: the seeded detail pages", async ({ browser }) => {
      const [rounds, orders, shipments] = await Promise.all([
        envelope<{ id: string; status: string }[]>(await apiGet("/smp/sampling-rounds?pageSize=100")),
        envelope<{ id: string; status: string }[]>(await apiGet("/eng/production-orders?pageSize=100")),
        envelope<{ id: string; status: string }[]>(await apiGet("/shp/shipments?pageSize=100")),
      ]);
      const sent = rounds.find((r) => r.status === "Sent");
      const released = orders.find((o) => o.status === "Released");
      const dispatched = shipments.find((s) => s.status === "Dispatched");
      const paths = [
        sent && `/en/sampling/${sent.id}`,
        released && `/en/production/${released.id}`,
        dispatched && `/en/shipment/${dispatched.id}`,
      ].filter((path): path is string => Boolean(path));
      test.skip(paths.length === 0, "the demo seed rows — run the full suite");
      const ctx = await openDark(browser);
      const page = await ctx.newPage();
      for (const path of paths) {
        await page.goto(path);
        await assertClean(page);
      }
      await ctx.close();
    });
  });
});
