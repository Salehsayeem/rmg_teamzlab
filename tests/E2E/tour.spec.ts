import { expect, test, type Page } from "@playwright/test";
import { saveStateTourDismissed, STATE_FILE } from "./harness";

/**
 * First-run tour wizard contract pin (tour-wizard plan §Task 2), aligned with
 * the landed wizard (feat/tour-web, feature commit ee24746, merged as 9ba5b19
 * — history: this spec went RED at BASE 53d54ac before the feature existed).
 *
 * Pinned contract, values verbatim from the app's dicts (en):
 *   - dialog: role="dialog" (informational modal, controller ruling) named by
 *     dict.tour.title "Getting started" — the name also disambiguates from the
 *     MobileNav drawer, the app's other role="dialog";
 *   - footer: "Skip tour" / "Back" / "Next"; counter "Step {n} of 9";
 *   - buyers step CTA "Go to Buyers" → /en/buyers, tour closed;
 *   - flag key: localStorage["rmg-tour-done"] (the app's TOUR_STORAGE_KEY);
 *   - header help button "Open the guided tour" (dict.tour.open) re-opens.
 *
 * Storage isolation (review focus #4 — tour tests cannot leak the flag into
 * or from other specs):
 *   - Every login writes STATE_FILE through harness.saveStateTourDismissed
 *     (R-TW-3): the flag is preset, so flow/nav-focus/screenshots start
 *     tour-free — the wizard's backdrop would otherwise overlay their pages.
 *   - storageState DOES carry localStorage between contexts, and workers:1
 *     runs specs alphabetically (flow → nav-focus → screenshots → tour) — so
 *     every first-run test below clears "rmg-tour-done" and reloads before
 *     asserting auto-open, neutralizing whatever the file carried.
 *   - Tests never re-save storageState after dismissing, so a flag set inside
 *     a test dies with its context: nothing writes it back to STATE_FILE.
 */

const ADMIN = { email: "admin@tzl.demo", password: "Admin#12345" };
const FLAG_KEY = "rmg-tour-done";

/** The wizard dialog: role="dialog" scoped by its accessible name. */
function tourDialog(page: Page): ReturnType<Page["getByRole"]> {
  return page.getByRole("dialog", { name: "Getting started" });
}

/** First-run dashboard: session via STATE_FILE, then wipe the preset
 * rmg-tour-done and reload so the app mounts with a genuinely fresh flag. */
async function gotoFirstRunDashboard(page: Page): Promise<void> {
  await page.goto("/en/dashboard");
  await page.evaluate((key) => localStorage.removeItem(key), FLAG_KEY);
  await page.reload();
  // Streaming tiles settle once the reads land (flow.spec's convention).
  await expect(page.getByRole("status")).toBeHidden();
}

test.describe("first-run tour wizard contract", () => {
  // Not describe.serial: each contract test below is an independent first-run
  // scenario built from STATE_FILE (fresh context per test). workers:1 (config)
  // keeps declaration order, so the login still writes the state file first.
  test("login via UI reaches the dashboard", async ({ page }) => {
    await page.goto("/en/login");
    await page.getByLabel("Email").fill(ADMIN.email);
    await page.getByLabel("Password").fill(ADMIN.password);
    await page.getByRole("button", { name: "Sign in" }).click();

    await page.waitForURL("**/en/dashboard");
    await expect(page.getByRole("status")).toBeHidden();
    // R-TW-3: preset the flag so the state every later test rides starts
    // tour-free; the first-run tests below clear it explicitly.
    await saveStateTourDismissed(page);
  });

  test.describe("on a signed-in first run", () => {
    test.use({ storageState: STATE_FILE });

    // Contract (1): fresh browser state on the first signed-in page → the
    // tour dialog is visible (auto-open).
    test("the tour auto-opens on the first signed-in page", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = tourDialog(page);
      await expect(tour).toBeVisible();
      // It is the wizard: the pinned footer is present.
      await expect(tour.getByRole("button", { name: "Skip tour" })).toBeVisible();
    });

    // Contract (2): Next advances steps and the counter updates — pinned to
    // the landed counter copy ("Step {n} of 9").
    test("Next advances the steps and the step counter updates", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = tourDialog(page);
      await expect(tour).toBeVisible();
      await expect(tour).toContainText("Step 1 of 9");
      await tour.getByRole("button", { name: "Next" }).click();
      await expect(tour).toContainText("Step 2 of 9");
    });

    // Contract (3): the buyers step's "Go to Buyers" navigates to /en/buyers
    // and the tour is closed.
    test("the buyers step's Go to Buyers navigates to /en/buyers and closes the tour", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = tourDialog(page);
      await expect(tour).toBeVisible();
      // Steps are pinned 1 welcome → 2 dashboard → 3 buyer (STEP_ORDER).
      await tour.getByRole("button", { name: "Next" }).click();
      await tour.getByRole("button", { name: "Next" }).click();
      // Plain <a href> with an onClick close: full navigation, tour gone.
      await tour.getByRole("link", { name: "Go to Buyers" }).click();
      await page.waitForURL("**/en/buyers");
      await expect(tourDialog(page)).toBeHidden();
    });

    // Contract (4): Skip sets the flag — after skip, a reload does NOT
    // re-open the tour.
    test("Skip tour sets the flag: a reload does not re-open the tour", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = tourDialog(page);
      await expect(tour).toBeVisible();
      await tour.getByRole("button", { name: "Skip tour" }).click();
      await expect(tour).toBeHidden();
      // The pinned key must be set (any close path sets it — review focus #2).
      expect(await page.evaluate((key) => localStorage.getItem(key), FLAG_KEY)).not.toBeNull();
      // And the flag is what suppresses the auto-open on the next load.
      await page.reload();
      await expect(tourDialog(page)).toBeHidden();
    });

    // Contract (5): the header help button re-opens the tour after it was
    // dismissed (the flag never blocks reopen — review focus #2).
    test("the header help button re-opens the tour after it was dismissed", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = tourDialog(page);
      await expect(tour).toBeVisible();
      await tour.getByRole("button", { name: "Skip tour" }).click();
      await expect(tour).toBeHidden();
      // The trigger lives in the header (banner) with aria-label dict.tour.open.
      const help = page.getByRole("banner").getByRole("button", { name: "Open the guided tour" });
      await expect(help).toBeVisible();
      await help.click();
      await expect(tourDialog(page)).toBeVisible();
    });

    // Close-out pin (costing ledger LOOP-OBS-1: "a fresh document right after a
    // locale switch re-opened the tour"). rmg-tour-done is one origin-wide flag —
    // it must not depend on the locale — so a dismissed tour stays dismissed across
    // the switch in BOTH directions, through the header's own link and through fresh
    // documents. Each run starts from a genuinely first-run context: the flag is
    // cleared, the wizard auto-opens, is dismissed once, then never comes back.
    for (const [from, to, names] of [
      ["en", "bn", { skip: "Skip tour", switchTo: /বাংলা/, heading: "ড্যাশবোর্ড" }],
      ["bn", "en", { skip: "ট্যুর বাদ দিন", switchTo: /^EN(\s|$)/, heading: "Dashboard" }],
    ] as const) {
      test(`a dismissed tour stays closed across a locale switch (${from} → ${to})`, async ({ page }) => {
        await page.goto(`/${from}/dashboard`);
        await page.evaluate((key) => localStorage.removeItem(key), FLAG_KEY);
        await page.reload();
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByRole("dialog")).toBeVisible(); // first run: the wizard auto-opens
        await page.getByRole("button", { name: names.skip }).click();
        await expect(page.getByRole("dialog")).toBeHidden();
        expect(await page.evaluate((key) => localStorage.getItem(key), FLAG_KEY)).not.toBeNull();

        // The header's language switch (soft navigation)...
        await page.getByRole("banner").getByRole("link", { name: names.switchTo }).click();
        await page.waitForURL(`**/${to}/dashboard`);
        await expect(page.getByRole("heading", { name: names.heading })).toBeVisible();
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByRole("dialog")).toHaveCount(0);

        // ...and fresh documents right behind it must not bring the wizard back.
        await page.goto(`/${to}/dashboard`);
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByRole("dialog")).toHaveCount(0);
        await page.goto(`/${to}/buyers`);
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByRole("dialog")).toHaveCount(0);
        // One flag, both locales.
        expect(await page.evaluate((key) => localStorage.getItem(key), FLAG_KEY)).not.toBeNull();
      });
    }
  });
});
