import { mkdirSync } from "node:fs";
import path from "node:path";
import { expect, test, type Browser, type Page } from "@playwright/test";
import { apiGet, apiPost, apiPut, envelope, sessionToken } from "./harness";

/**
 * T23 screenshot sweep: light/dark × en/bn of login, dashboard, buyers, styles,
 * BOM, orders, costing — plus the order capture form, a Draft order detail and the
 * stale-revision conflict banner (review focus #3). Output goes to the plan
 * folder in the MAIN checkout: .superpowers/sdd/01_Plan/t23-screens/.
 *
 * Runs after flow.spec.ts (alphabetical order, workers: 1) so the journey's
 * data exists and the dashboard shows the Confirmed badge. The storage state
 * from the journey's single UI login drives every page here.
 */

// E2E_SCREEN_DIR redirects the PNGs for a run that must not write into the main
// checkout (a lane working in its own worktree); unset, the plan folder stands.
const OUT_DIR = process.env.E2E_SCREEN_DIR
  ? path.resolve(process.env.E2E_SCREEN_DIR)
  : path.resolve(__dirname, "..", "..", "..", "..", ".superpowers", "sdd", "01_Plan", "t23-screens");
const STATE_FILE = path.join(__dirname, ".run", "state.json");
const LANGS = ["en", "bn"] as const;
const THEMES = ["light", "dark"] as const;

type Shot = { name: string; path: (lang: string) => string; ready: (page: Page, lang: string) => Promise<void> };

// Ready probes: streaming pages show a role="status" skeleton until their reads land.
const READY: Record<string, (page: Page, lang: string) => Promise<void>> = {
  login: async (page, lang) => {
    await expect(page.getByRole("button", { name: lang === "bn" ? "সাইন ইন" : "Sign in" })).toBeVisible();
  },
  default: async (page) => {
    await expect(page.getByRole("status")).toBeHidden();
  },
};

const SHOTS: Shot[] = [
  { name: "login", path: (l) => `/${l}/login`, ready: READY.login },
  { name: "dashboard", path: (l) => `/${l}/dashboard`, ready: READY.default },
  { name: "buyers", path: (l) => `/${l}/buyers`, ready: READY.default },
  { name: "styles", path: (l) => `/${l}/styles`, ready: READY.default },
  {
    name: "bom",
    path: (l) => `/${l}/styles/${sty001}/bom`,
    ready: async (page, lang) => {
      await expect(page.getByRole("status")).toBeHidden();
      // Heading, not text: the section's aria-label duplicates the word "Lines".
      await expect(page.getByRole("heading", { name: lang === "bn" ? "লাইনসমূহ" : "Lines" })).toBeVisible();
    },
  },
  {
    name: "orders",
    path: (l) => `/${l}/orders`,
    ready: async (page, lang) => {
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("cell", { name: "ORD-001" })).toBeVisible();
      await expect(page.getByText(lang === "bn" ? "অর্ডার" : "Customer orders").first()).toBeVisible();
    },
  },
  {
    name: "costing",
    path: (l) => `/${l}/costing`,
    ready: async (page) => {
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("cell", { name: "CST-001" })).toBeVisible();
    },
  },
  {
    name: "costing-detail",
    path: (l) => `/${l}/costing/${cst001}`,
    ready: async (page, lang) => {
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("heading", { name: "CST-001", level: 1 })).toBeVisible();
      // The Submitted demo sheet: the Approve affordance is up for the admin.
      await expect(page.getByRole("button", { name: lang === "bn" ? "অনুমোদন" : "Approve" })).toBeEnabled();
    },
  },
  { name: "account", path: (l) => `/${l}/account`, ready: READY.default },
  { name: "materials", path: (l) => `/${l}/materials`, ready: READY.default },
  { name: "users", path: (l) => `/${l}/users`, ready: READY.default },
  { name: "audit", path: (l) => `/${l}/audit`, ready: READY.default },
  { name: "facilities", path: (l) => `/${l}/facilities`, ready: READY.default },
  {
    name: "sampling",
    path: (l) => `/${l}/sampling`,
    ready: async (page, lang) => {
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("cell", { name: "SMP-001" })).toBeVisible();
    },
  },
  {
    name: "production",
    path: (l) => `/${l}/production`,
    ready: async (page) => {
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("cell", { name: "PRO-001" })).toBeVisible();
    },
  },
  {
    name: "shipment",
    path: (l) => `/${l}/shipment`,
    ready: async (page) => {
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("cell", { name: "SHP-001" })).toBeVisible();
    },
  },
  {
    // The seeded consignment's detail page, pack list table in place (plan ruling R-SHP-1).
    name: "shipment-detail",
    path: (l) => `/${l}/shipment/${shp001}`,
    ready: async (page) => {
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("table")).toBeVisible();
    },
  },
];

// Seeded demo style (3×4 matrix, released 3-line BOM), cost sheet (CST-001,
// Submitted) and consignment — resolved once via the API.
let sty001 = "";
let cst001 = "";
let shp001 = "";

async function snap(browser: Browser, shot: Shot, theme: string, lang: string): Promise<void> {
  const ctx = await browser.newContext({ storageState: STATE_FILE });
  await ctx.addInitScript((t) => localStorage.setItem("rmg-theme", t), theme);
  // Parked-minors fix: preset the tour flag so a stale STATE_FILE can never bake
  // the wizard into the PNGs (the flag's presence is what matters).
  await ctx.addInitScript(() => localStorage.setItem("rmg-tour-done", "1"));
  const page = await ctx.newPage();
  await page.goto(shot.path(lang));
  await shot.ready(page, lang);
  await page.screenshot({ path: path.join(OUT_DIR, `${shot.name}-${theme}-${lang}.png`), fullPage: true });
  await ctx.close();
}

test.describe("screenshots", () => {
  test.beforeAll(async () => {
    mkdirSync(OUT_DIR, { recursive: true });
    const [styles, sheets, shipments] = await Promise.all([
      envelope<{ id: string; code: string }[]>(await apiGet("/pdm/styles")),
      envelope<{ id: string; code: string }[]>(await apiGet("/cst/cost-sheets?pageSize=100")),
      envelope<{ id: string; code: string }[]>(await apiGet("/shp/shipments?pageSize=100")),
    ]);
    sty001 = styles.find((s) => s.code === "STY-001")!.id;
    cst001 = sheets.find((s) => s.code === "CST-001")!.id;
    shp001 = shipments.find((s) => s.code === "SHP-001")!.id;
  });

  for (const shot of SHOTS) {
    test(`sweep: ${shot.name}`, async ({ browser }) => {
      test.setTimeout(180_000);
      for (const theme of THEMES) for (const lang of LANGS) await snap(browser, shot, theme, lang);
    });
  }

  // The tutorial's two views, opened from the sidebar's Tutorial entry — viewport shots, since
  // the modal is fixed. Bangla labels are copied from bn.ts (dict.tour.trigger / title / tabs).
  test("tutorial, both views", async ({ browser }) => {
    test.setTimeout(120_000);
    const words = (lang: string) =>
      lang === "bn"
        ? {
            entry: "টিউটোরিয়াল",
            dialog: "শুরু করার নির্দেশিকা",
            views: "টিউটোরিয়ালের ভিউ",
            role: "আপনার ভূমিকা",
            costing: /^কস্ট শিট/,
          }
        : { entry: "Tutorial", dialog: "Getting started", views: "Tutorial views", role: "Your role", costing: /^Cost sheets/ };
    for (const theme of THEMES) {
      for (const lang of LANGS) {
        const w = words(lang);
        const ctx = await browser.newContext({ storageState: STATE_FILE });
        await ctx.addInitScript((t) => localStorage.setItem("rmg-theme", t), theme);
        await ctx.addInitScript(() => localStorage.setItem("rmg-tour-done", "1"));
        const page = await ctx.newPage();
        await page.goto(`/${lang}/dashboard`);
        await expect(page.getByRole("status")).toBeHidden();
        await page.getByRole("complementary").getByRole("button", { name: w.entry }).click();
        const tour = page.getByRole("dialog", { name: w.dialog });
        await tour.getByRole("button", { name: w.costing }).click();
        await page.screenshot({ path: path.join(OUT_DIR, `tutorial-journey-${theme}-${lang}.png`) });
        await tour.getByRole("group", { name: w.views }).getByRole("button", { name: w.role, exact: true }).click();
        await expect(tour.getByRole("heading", { level: 3 })).toBeVisible();
        // The view buttons change colour through a transition; a shot taken before it ends shows
        // two half-tinted buttons (the same trap as flipping the theme class after load).
        await page.evaluate(() =>
          Promise.all(
            document
              .getAnimations()
              .filter((animation) => animation.effect?.getTiming().iterations !== Infinity)
              .map((animation) => animation.finished),
          ),
        );
        await page.screenshot({ path: path.join(OUT_DIR, `tutorial-role-${theme}-${lang}.png`) });
        await ctx.close();
      }
      // The phone composition of the same modal (the drawer carries the entry there).
      const phone = await browser.newContext({ storageState: STATE_FILE, viewport: { width: 390, height: 844 } });
      await phone.addInitScript((t) => localStorage.setItem("rmg-theme", t), theme);
      await phone.addInitScript(() => localStorage.setItem("rmg-tour-done", "1"));
      const page = await phone.newPage();
      await page.goto("/en/dashboard");
      await expect(page.getByRole("status")).toBeHidden();
      await page.getByRole("button", { name: "Open menu" }).click();
      await page.locator("#mobile-nav-drawer").getByRole("button", { name: "Tutorial" }).click();
      const tour = page.getByRole("dialog", { name: "Getting started" });
      await tour.getByRole("button", { name: /^Cost sheets/ }).click();
      await page.screenshot({ path: path.join(OUT_DIR, `tutorial-journey-${theme}-en-390.png`) });
      await phone.close();
    }
  });

  test("order capture form", async ({ browser }) => {
    test.setTimeout(120_000);
    const capture: Shot = {
      name: "order-capture",
      path: (l) => `/${l}/orders/new`,
      ready: async (page, lang) => {
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByRole("heading", { name: lang === "bn" ? "নতুন অর্ডার" : "New order" })).toBeVisible();
      },
    };
    for (const theme of THEMES) {
      await snap(browser, capture, theme, "en");
      await snap(browser, capture, theme, "bn");
    }
  });

  test("order detail draft + stale-revision conflict banner", async ({ browser }) => {
    test.setTimeout(120_000);
    const orders = await envelope<{ id: string; code: string; status: string }[]>(
      await apiGet("/ord/customer-orders?pageSize=100"),
    );
    const draft = orders.find((o) => o.code === "ORD-E2E-03");
    test.skip(!draft, "ORD-E2E-03 comes from flow.spec.ts — run the full suite");

    // Draft detail (confirm affordances visible).
    const detail: Shot = { name: "order-detail-draft", path: (l) => `/${l}/orders/${draft!.id}`, ready: READY.default };
    await snap(browser, detail, "light", "en");
    await snap(browser, detail, "dark", "en");

    // Conflict: this viewer loads the Draft detail, a concurrent confirm moves
    // the revision under it, then the viewer's own Confirm attempt returns 409 —
    // the stale-revision banner renders (T14 pin, review focus #3).
    const ctx = await browser.newContext({ storageState: STATE_FILE });
    await ctx.addInitScript((t) => localStorage.setItem("rmg-theme", t), "light");
    const page = await ctx.newPage();
    await page.goto(`/en/orders/${draft!.id}`);
    await expect(page.getByRole("status")).toBeHidden();
    await apiPost(`/ord/customer-orders/${draft!.id}/confirm`, { expectedRevision: 1 });
    await page.getByRole("button", { name: "Confirm order" }).click();
    await page
      .locator("form")
      .filter({ hasText: "Confirming locks the order at its current revision" })
      .getByRole("button", { name: "Confirm order" })
      .click();
    await expect(page.getByText("This order was updated by another user")).toBeVisible();
    await page.screenshot({ path: path.join(OUT_DIR, "order-detail-conflict-light-en.png"), fullPage: true });
    await ctx.close();
  });

  test("sampling detail: actionable Sent round + Rejected reason callout (Task 4)", async ({ browser }) => {
    test.setTimeout(120_000);
    const rounds = await envelope<{ id: string; code: string; status: string; rejectReason: string | null }[]>(
      await apiGet("/smp/sampling-rounds?pageSize=100"),
    );
    const sent = rounds.find((r) => r.status === "Sent");
    const rejected = rounds.find((r) => r.status === "Rejected" && r.rejectReason);
    test.skip(!sent || !rejected, "Sent/Rejected rounds come from screens.spec.ts Task 4 probes — run the full suite");

    // Actionable state: a Sent round with the decision panel visible (admin token
    // from STATE_FILE holds every perm, so Approve/Reject are enabled).
    const sentShot: Shot = {
      name: "sampling-detail-sent",
      path: (l) => `/${l}/sampling/${sent!.id}`,
      ready: async (page, lang) => {
        await expect(page.getByRole("status")).toBeHidden();
        await expect(
          page.getByRole("button", { name: lang === "bn" ? "অনুমোদন" : "Approve" }),
        ).toBeEnabled();
      },
    };
    for (const theme of THEMES) for (const lang of LANGS) await snap(browser, sentShot, theme, lang);

    // Terminal-bad state: Rejected badge + prominent error-tint reason callout.
    const rejectedShot: Shot = {
      name: "sampling-detail-rejected",
      path: (l) => `/${l}/sampling/${rejected!.id}`,
      ready: async (page, lang) => {
        await expect(page.getByRole("status")).toBeHidden();
        await expect(
          page.getByRole("heading", { name: lang === "bn" ? "প্রত্যাখ্যানের কারণ" : "Reject reason" }),
        ).toBeVisible();
      },
    };
    for (const theme of THEMES) for (const lang of LANGS) await snap(browser, rejectedShot, theme, lang);
  });

  // Shipment pack list (plan ruling R-SHP-1): the read view with its reconciliation note, and the
  // editor — on a Draft consignment of the journey's order whose lines do not add up to its carton
  // count. The fixture is built through the API; sizes are picked from the order's open quantities.
  test("shipment pack list: read view with the reconciliation note, and the editor", async ({ browser }) => {
    test.setTimeout(180_000);
    const orders = await envelope<{ id: string; code: string }[]>(await apiGet("/ord/customer-orders?pageSize=100"));
    const order = orders.find((o) => o.code === "ORD-E2E-01");
    test.skip(!order, "ORD-E2E-01 comes from flow.spec.ts — run the full suite");
    const shipment = await envelope<{ id: string }>(
      await apiPost("/shp/shipments", {
        code: `SHP-E2E-SCR-${Date.now()}`,
        customerOrderId: order!.id,
        facilityId: null,
        cartons: 10,
        shipmentDate: "2026-12-20",
        carrier: "Screenshot Cargo",
        consignmentNo: "CN-SHP-SCR-1",
      }),
    );
    const pack = await envelope<{
      options: { orderLineId: string; colorCode: string; sizeCode: string; remainingQty: number }[];
    }>(await apiGet(`/shp/shipments/${shipment.id}/pack-list`));
    // Two sizes with room for a carton of 20 each: 2 packed cartons under a consignment of 10.
    const open = pack.options.filter((option) => option.remainingQty >= 20).slice(0, 2);
    test.skip(open.length < 2, "ORD-E2E-01 needs two sizes with open quantity");
    await envelope(
      await apiPut(`/shp/shipments/${shipment.id}/pack-list`, {
        expectedRevision: 1,
        lines: open.map((option) => ({
          orderLineId: option.orderLineId,
          colorCode: option.colorCode,
          sizeCode: option.sizeCode,
          cartons: 1,
          unitsPerCarton: 20,
        })),
      }),
    );

    const note = /Dispatch needs the two to match|প্রেরণের আগে দুটো সমান হতে হবে/;
    const read: Shot = {
      name: "shipment-pack-list",
      path: (l) => `/${l}/shipment/${shipment.id}`,
      ready: async (page) => {
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByRole("table")).toBeVisible();
        await expect(page.getByText(note)).toBeVisible(); // the note names both carton counts
      },
    };
    const editor: Shot = {
      name: "shipment-pack-list-editor",
      path: (l) => `/${l}/shipment/${shipment.id}`,
      ready: async (page, lang) => {
        await expect(page.getByRole("status")).toBeHidden();
        await page.getByRole("button", { name: lang === "bn" ? "প্যাক তালিকা সম্পাদনা" : "Edit pack list" }).click();
        await expect(page.getByRole("combobox").first()).toBeVisible();
      },
    };
    for (const shot of [read, editor]) for (const theme of THEMES) for (const lang of LANGS) await snap(browser, shot, theme, lang);
  });
});
