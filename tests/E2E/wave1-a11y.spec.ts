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
});

// Production BOM snapshot (R-ENG-1): the order detail with a CAPTURED material list — the demo
// seed's PRO-001 — in both locales and both themes. Dark mode rides the stored rmg-theme preference
// (init script before first paint), never a class toggled after load.
test.describe("a11y: production order with a captured material list", () => {
  test.use({ storageState: STATE_FILE });

  test("no serious/critical violations: /{en,bn}/production/{id} with a captured list (light + dark)", async ({ browser }) => {
    // The first Released order that actually holds captured lines (confirmed on the wire, not by status).
    const orders = await envelope<{ id: string; status: string }[]>(await apiGet("/eng/production-orders?pageSize=100"));
    let capturedId = "";
    for (const order of orders) {
      if (order.status !== "Released") continue;
      const bom = await envelope<{ source: string; lines: unknown[] }>(await apiGet(`/eng/production-orders/${order.id}/bom`));
      if (bom.source === "Snapshot" && bom.lines.length > 0) {
        capturedId = order.id;
        break;
      }
    }
    test.skip(!capturedId, "the captured list comes from the demo seed (PRO-001) — run the full suite");

    // Every sweep is reported in one assertion: a hit in dark / en must not hide what dark / bn holds.
    const found: string[] = [];
    for (const theme of ["light", "dark"]) {
      const ctx = await browser.newContext({ storageState: STATE_FILE });
      await ctx.addInitScript((t) => localStorage.setItem("rmg-theme", t), theme);
      const page = await ctx.newPage();
      for (const lang of ["en", "bn"]) {
        await page.goto(`/${lang}/production/${capturedId}`);
        await expect(page.getByRole("status")).toBeHidden();
        const list = page.getByRole("region", { name: lang === "bn" ? "মালের তালিকা" : "Material list" });
        await expect(list.getByRole("table")).toBeVisible(); // the captured list, rendered
        const results = await new AxeBuilder({ page })
          .withTags(["wcag2a", "wcag2aa", "wcag21aa"])
          .analyze();
        const bad = results.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
        // Each failing node travels with its target and check data — a contrast hit is only readable
        // together with its two colours.
        found.push(
          ...bad.flatMap((v) =>
            v.nodes.map(
              (n) => `${theme} / ${lang}: ${v.id} (${v.impact}) ${n.target.join(" ")} ${JSON.stringify(n.any ?? [])}`,
            ),
          ),
        );
      }
      await ctx.close();
    }
    expect(found).toEqual([]);
  });
});
