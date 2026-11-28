import { expect, test, type Page } from "@playwright/test";
import { STATE_FILE } from "./harness";

/**
 * First-run tour wizard contract pin (tour-wizard plan §Task 2) — RED at BASE
 * 53d54ac by design: the dialog, header help button and rmg-tour-done flag do
 * not exist yet (feat/tour-web owns them); green is proven at the controller
 * gate on merged main. Deliberately NOT made to pass here.
 *
 * Pinned contract (values verbatim from the plan/briefs):
 *   - dialog: the house alertdialog pattern (ReleasePanel, BomForms.tsx) —
 *     located by ROLE, not by title copy (dict.tour.* strings are Task 1's);
 *   - footer: "Skip tour" / "Back" / "Next"; buyers step action "Go to Buyers"
 *     as a plain <a href> that closes the tour on a full navigation;
 *   - flag key: localStorage["rmg-tour-done"] (rmg-theme convention).
 *
 * Storage isolation (review focus #4 — tour tests cannot leak the flag into
 * or from other specs):
 *   - This spec does its own UI login and overwrites STATE_FILE exactly once,
 *     BEFORE any tour interaction. The flag is only set when the tour is
 *     closed, so the saved state is flag-free by construction.
 *   - Playwright storageState DOES carry localStorage between contexts, and
 *     workers:1 runs specs alphabetically (flow → nav-focus → screenshots →
 *     tour) — so every first-run test below clears "rmg-tour-done" and
 *     reloads before asserting auto-open, neutralizing whatever the file (or
 *     a future spec's dismissal) put there.
 *   - Tests never re-save storageState after dismissing, so a flag set inside
 *     a test dies with its context: nothing writes it back to STATE_FILE.
 */

const ADMIN = { email: "admin@tzl.demo", password: "Admin#12345" };
const FLAG_KEY = "rmg-tour-done";

/** First-run dashboard: session via STATE_FILE, then wipe any carried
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
    // Saved BEFORE any tour interaction: closing the tour is what sets the
    // flag, so the storage state every later test rides stays flag-free.
    await page.context().storageState({ path: STATE_FILE });
  });

  test.describe("on a signed-in first run", () => {
    test.use({ storageState: STATE_FILE });

    // Contract (1): fresh browser state on the first signed-in page → the
    // tour dialog is visible (auto-open).
    test("the tour auto-opens on the first signed-in page", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = page.getByRole("alertdialog");
      await expect(tour).toBeVisible();
      // It is the wizard, not some other dialog: the pinned footer is present.
      await expect(tour.getByRole("button", { name: "Skip tour" })).toBeVisible();
    });

    // Contract (2): Next advances steps and the counter updates.
    test("Next advances the steps and the step counter updates", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = page.getByRole("alertdialog");
      await expect(tour).toBeVisible();
      // Counter/dots/step copy is Task 1's (dict.tour.*), so the pin is
      // behavioral: one Next must change what the dialog shows. textContent
      // + not.toHaveText keeps both sides under the same whitespace
      // normalization, so only real step content can satisfy the diff.
      const first = await tour.textContent();
      await tour.getByRole("button", { name: "Next" }).click();
      await expect(tour).not.toHaveText(first!);
    });

    // Contract (3): the buyers step's "Go to Buyers" navigates to /en/buyers
    // and the tour is closed.
    test("the buyers step's Go to Buyers navigates to /en/buyers and closes the tour", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = page.getByRole("alertdialog");
      await expect(tour).toBeVisible();
      // Steps are pinned 1 welcome → 2 dashboard → 3 create buyer (plan §Task 1).
      await tour.getByRole("button", { name: "Next" }).click();
      await tour.getByRole("button", { name: "Next" }).click();
      // Plain <a href> with an onClick close: full navigation, tour gone.
      await tour.getByRole("link", { name: "Go to Buyers" }).click();
      await page.waitForURL("**/en/buyers");
      await expect(page.getByRole("alertdialog")).toBeHidden();
    });

    // Contract (4): Skip sets the flag — after skip, a reload does NOT
    // re-open the tour.
    test("Skip tour sets the flag: a reload does not re-open the tour", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = page.getByRole("alertdialog");
      await expect(tour).toBeVisible();
      await tour.getByRole("button", { name: "Skip tour" }).click();
      await expect(tour).toBeHidden();
      // The pinned key must be set (any close path sets it — review focus #2).
      expect(await page.evaluate((key) => localStorage.getItem(key), FLAG_KEY)).not.toBeNull();
      // And the flag is what suppresses the auto-open on the next load.
      await page.reload();
      await expect(page.getByRole("alertdialog")).toBeHidden();
    });

    // Contract (5): the header help button re-opens the tour after it was
    // dismissed (the flag never blocks reopen — review focus #2).
    test("the header help button re-opens the tour after it was dismissed", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = page.getByRole("alertdialog");
      await expect(tour).toBeVisible();
      await tour.getByRole("button", { name: "Skip tour" }).click();
      await expect(tour).toBeHidden();
      // The help button's accessible name is dict-driven (Task 1's copy, not
      // pinned verbatim by the briefs). The only header buttons mentioning a
      // tour or help are the wizard trigger, so match on the concept, scoped
      // to the banner (no other header button can collide).
      const help = page.getByRole("banner").getByRole("button", { name: /tour|help/i });
      await expect(help).toBeVisible();
      await help.click();
      await expect(tour).toBeVisible();
    });
  });
});
