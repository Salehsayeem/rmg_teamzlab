import { expect, test, type Browser, type BrowserContext, type Locator, type Page } from "@playwright/test";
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
  "/en/costing",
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
  "/bn/costing",
  "/en/login",
  "/bn/login",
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

  test("no serious/critical violations: /en/costing/{id} (seeded Submitted sheet)", async ({ page }) => {
    const sheets = await envelope<{ id: string; status: string }[]>(await apiGet("/cst/cost-sheets?pageSize=100"));
    const submitted = sheets.find((s) => s.status === "Submitted");
    test.skip(!submitted, "the Submitted sheet comes from the demo seed — run the full suite");
    await page.goto(`/en/costing/${submitted!.id}`);
    await expect(page.getByRole("status")).toBeHidden();
    const results = await new AxeBuilder({ page })
      .withTags(["wcag2a", "wcag2aa", "wcag21aa"])
      .analyze();
    const bad = results.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
    expect(bad.map((v) => `${v.id} (${v.impact}) ×${v.nodes.length}`)).toEqual([]);
  });

  // The sweep above measures resting states only. A link that tints to the brand blue
  // under the pointer (text-primary #5d87ff = 3.29:1 on white) passes the sweep and
  // fails the 4.5:1 floor the moment somebody hovers it — so every link on the public
  // auth pages is hovered and measured, in the light theme where the brand blue is weakest.
  test("auth page links keep 4.5:1 contrast under the pointer", async ({ browser }) => {
    const fresh = await browser.newContext({ storageState: { cookies: [], origins: [] } });
    await fresh.addInitScript(() => localStorage.setItem("rmg-theme", "light"));
    const page = await fresh.newPage();
    // Every link of every public auth page, by visible label (Bangla copied from bn.ts).
    // The login and signup pages carry the header's language switch; the token pages
    // are bare. A new link here must be measured too — add it to its page's list.
    const pages: { path: string; labels: string[] }[] = [
      { path: "/en/login", labels: ["বাংলা — Switch language"] },
      { path: "/bn/login", labels: ["EN — ভাষা পরিবর্তন"] },
      {
        path: "/en/signup",
        labels: ["বাংলা — Switch language", "Already have an account? Sign in"],
      },
      {
        path: "/bn/signup",
        labels: ["EN — ভাষা পরিবর্তন", "ইতিমধ্যে অ্যাকাউন্ট আছে? সাইন ইন করুন"],
      },
      { path: "/en/verify?token=junktoken123", labels: ["Sign in"] },
      { path: `/en/invite/${"0".repeat(64)}`, labels: ["Already have an account? Sign in"] },
    ];
    for (const { path, labels } of pages) {
      await page.goto(path);
      // The token pages stream inside Suspense: count links only once the page's own
      // heading has landed, or a Suspense fallback sails past as "no links here".
      await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
      const links = page.getByRole("link");
      const seen: string[] = [];
      for (let i = 0; i < (await links.count()); i++) {
        const link = links.nth(i);
        // The name assistive technology gets: the language switch's aria-label, else its text.
        const label = ((await link.getAttribute("aria-label")) ?? (await link.innerText())).trim();
        seen.push(label);
        const ratio = await hoverContrast(link);
        expect(ratio, `${path} — link "${label}"`).toBeGreaterThanOrEqual(4.5);
      }
      // The probe must have measured the page's real links, not sailed past a fallback.
      expect(seen, path).toEqual(labels);
    }
    await fresh.close();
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
      const [rounds, orders, shipments, sheets] = await Promise.all([
        envelope<{ id: string; status: string }[]>(await apiGet("/smp/sampling-rounds?pageSize=100")),
        envelope<{ id: string; status: string }[]>(await apiGet("/eng/production-orders?pageSize=100")),
        envelope<{ id: string; status: string }[]>(await apiGet("/shp/shipments?pageSize=100")),
        envelope<{ id: string; status: string }[]>(await apiGet("/cst/cost-sheets?pageSize=100")),
      ]);
      const sent = rounds.find((r) => r.status === "Sent");
      const released = orders.find((o) => o.status === "Released");
      const dispatched = shipments.find((s) => s.status === "Dispatched");
      const submitted = sheets.find((s) => s.status === "Submitted");
      const paths = [
        sent && `/en/sampling/${sent.id}`,
        released && `/en/production/${released.id}`,
        dispatched && `/en/shipment/${dispatched.id}`,
        submitted && `/en/costing/${submitted.id}`,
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

/** WCAG contrast ratio of a link's text while hovered, against its effective
 *  background (semi-transparent hover tints are composited over their ancestors). */
async function hoverContrast(link: Locator): Promise<number> {
  await link.hover();
  await link.page().waitForTimeout(250); // transition-colors settles on the hover state
  return link.evaluate((el) => {
    const rgba = (css: string): number[] => {
      const m = (css.match(/[\d.]+/g) ?? []).map(Number);
      return m.length === 3 ? [...m, 1] : m;
    };
    const over = ([r, g, b, a]: number[], base: number[]): number[] => [
      r * a + base[0] * (1 - a),
      g * a + base[1] * (1 - a),
      b * a + base[2] * (1 - a),
    ];
    const backdrop = (node: Element | null): number[] =>
      node ? over(rgba(getComputedStyle(node).backgroundColor), backdrop(node.parentElement)) : [255, 255, 255];
    const luminance = ([r, g, b]: number[]): number => {
      const channel = (v: number): number => {
        const s = v / 255;
        return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
      };
      return 0.2126 * channel(r) + 0.7152 * channel(g) + 0.0722 * channel(b);
    };
    const base = backdrop(el.parentElement);
    const ink = luminance(over(rgba(getComputedStyle(el).color), base));
    const paper = luminance(base);
    return (Math.max(ink, paper) + 0.05) / (Math.min(ink, paper) + 0.05);
  });
}
