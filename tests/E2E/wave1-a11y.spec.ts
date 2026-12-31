import { expect, test } from "@playwright/test";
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

  // The static sweep above runs light mode only. The search page is swept in dark mode too — its
  // status pills are small text on a muted surface, the pair that loses contrast in dark themes —
  // and in bn, where the group titles and status words come from each module's dictionary.
  test("no serious/critical violations: /en/search and /bn/search (dark)", async ({ browser }) => {
    const ctx = await browser.newContext({ storageState: STATE_FILE });
    await ctx.addInitScript(() => localStorage.setItem("rmg-theme", "dark"));
    const page = await ctx.newPage();
    for (const path of ["/en/search?q=001", "/bn/search?q=001"]) {
      await page.goto(path);
      await expect(page.getByRole("status")).toBeHidden();
      const results = await new AxeBuilder({ page })
        .withTags(["wcag2a", "wcag2aa", "wcag21aa"])
        .analyze();
      const bad = results.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
      expect(bad.map((v) => `${v.id} (${v.impact}) ×${v.nodes.length}`)).toEqual([]);
    }
    await ctx.close();
  });

  // The shipment detail page with a pack list (plan ruling R-SHP-1): the seeded SHP-001 carries
  // twelve lines, so the card renders its read table and totals row. Swept in both locales and in
  // dark mode — its small secondary copy sits on the card surface, a pair the light-only sweep
  // above never measures in the dark theme.
  test("no serious/critical violations: /{en,bn}/shipment/{id} with a pack list (light + dark)", async ({ browser }) => {
    const shipments = await envelope<{ id: string; code: string }[]>(await apiGet("/shp/shipments?pageSize=100"));
    const seeded = shipments.find((s) => s.code === "SHP-001");
    test.skip(!seeded, "SHP-001 comes from the demo seed — run the full suite");
    const pack = await envelope<{ lines: unknown[] }>(await apiGet(`/shp/shipments/${seeded!.id}/pack-list`));
    test.skip(pack.lines.length === 0, "SHP-001's pack list comes from the demo seed — run the full suite");

    for (const theme of ["light", "dark"]) {
      const ctx = await browser.newContext({ storageState: STATE_FILE });
      await ctx.addInitScript((t) => localStorage.setItem("rmg-theme", t), theme);
      const page = await ctx.newPage();
      for (const lang of ["en", "bn"]) {
        await page.goto(`/${lang}/shipment/${seeded!.id}`);
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByRole("table")).toBeVisible(); // the pack list table, not a skeleton
        const results = await new AxeBuilder({ page })
          .withTags(["wcag2a", "wcag2aa", "wcag21aa"])
          .analyze();
        const bad = results.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
        expect(
          bad.map((v) => `${v.id} (${v.impact}) ×${v.nodes.length}`),
          `${theme} ${lang}`,
        ).toEqual([]);
      }
      await ctx.close();
    }
  });
});
