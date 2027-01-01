import { expect, test, type Page } from "@playwright/test";
import { saveStateTourDismissed, STATE_FILE } from "./harness";

/**
 * Tutorial contract pin. The first-run wizard (tour-wizard plan §Task 2, merged as
 * 9ba5b19) grew into the role-aware tutorial on 2026-12-31: the app's end-to-end
 * journey in plain words for people who do not come from garment manufacturing,
 * each step marked with what the signed-in role may do with it, plus a "Your role"
 * view. It is reached from the Tutorial entry at the bottom of the sidebar (the
 * drawer on phones) and still auto-opens once per browser.
 *
 * Pinned contract, values verbatim from the app's dicts (en):
 *   - dialog: role="dialog" (informational modal, controller ruling) named by
 *     dict.tour.title "Getting started" — the name also disambiguates from the
 *     MobileNav drawer, the app's other role="dialog";
 *   - positions "Introduction" → "Step {n} of 10" → "Wrap-up"; footer "Skip tour" /
 *     "Back" / "Next" / "Finish";
 *   - buyers step CTA "Go to Buyers" → /en/buyers, tutorial closed;
 *   - flag key: localStorage["rmg-tour-done"] (the app's TOUR_STORAGE_KEY);
 *   - sidebar button "Tutorial" (dict.tour.trigger) re-opens.
 *
 * Storage isolation (review focus #4 — tour tests cannot leak the flag into
 * or from other specs):
 *   - Every login writes STATE_FILE through harness.saveStateTourDismissed
 *     (R-TW-3): the flag is preset, so flow/nav-focus/screenshots start
 *     tour-free — the modal's backdrop would otherwise overlay their pages.
 *   - storageState DOES carry localStorage between contexts, and workers:1
 *     runs specs alphabetically — so every first-run test below clears
 *     "rmg-tour-done" and reloads before asserting auto-open, neutralizing
 *     whatever the file carried.
 *   - Tests never re-save storageState after dismissing, so a flag set inside
 *     a test dies with its context: nothing writes it back to STATE_FILE.
 */

const ADMIN = { email: "admin@tzl.demo", password: "Admin#12345" };
const FLAG_KEY = "rmg-tour-done";

/** The tutorial dialog: role="dialog" scoped by its accessible name. */
function tourDialog(page: Page): ReturnType<Page["getByRole"]> {
  return page.getByRole("dialog", { name: "Getting started" });
}

/** The Tutorial entry pinned at the bottom of the sidebar (the complementary landmark). */
function tutorialEntry(page: Page): ReturnType<Page["getByRole"]> {
  return page.getByRole("complementary").getByRole("button", { name: "Tutorial" });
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

/** Open the tutorial from the sidebar on a tour-dismissed session. */
async function openTutorial(page: Page): Promise<void> {
  await page.goto("/en/dashboard");
  await expect(page.getByRole("status")).toBeHidden();
  await tutorialEntry(page).click();
  await expect(tourDialog(page)).toBeVisible();
}

/** The journey's ten numbered steps: title, where its button leads, CTA label. */
const JOURNEY: [title: string, href: string, cta: string][] = [
  ["Buyers", "/en/buyers", "Go to Buyers"],
  ["Styles", "/en/styles", "Go to Styles"],
  ["BOM: the material recipe", "/en/styles", "Go to Styles"],
  ["Approve the style", "/en/styles", "Go to Styles"],
  ["Cost sheets", "/en/costing", "Go to Costing"],
  ["Sampling rounds", "/en/sampling", "Go to Sampling"],
  ["Orders", "/en/orders", "Go to Orders"],
  ["Confirm the order", "/en/orders", "Go to Orders"],
  ["Production orders", "/en/production", "Go to Production"],
  ["Shipments", "/en/shipment", "Go to Shipment"],
];

/** One of the two view buttons above the content ("The journey" / "Your role"). */
function viewTab(page: Page, name: "The journey" | "Your role"): ReturnType<Page["getByRole"]> {
  return tourDialog(page).getByRole("group", { name: "Tutorial views" }).getByRole("button", { name, exact: true });
}

/** A step's button in the list; its accessible name starts with the step's title. */
function stepButton(page: Page, title: string): ReturnType<Page["getByRole"]> {
  return tourDialog(page).getByRole("button", { name: new RegExp(`^${title}`) });
}

/** The demo roles' quick sign-in (login page buttons); a fresh context meets the tutorial first. */
async function signInAs(page: Page, role: "Merchandiser" | "Approver"): Promise<void> {
  await page.goto("/en/login");
  await page.getByRole("button", { name: role }).click();
  await page.waitForURL("**/en/dashboard");
  await expect(tourDialog(page)).toBeVisible(); // first run: the tutorial auto-opens
  await tourDialog(page).getByRole("button", { name: "Skip tour" }).click();
  await expect(tourDialog(page)).toBeHidden();
}

test.describe("tutorial contract", () => {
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
    // tutorial dialog is visible (auto-open).
    test("the tutorial auto-opens on the first signed-in page", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = tourDialog(page);
      await expect(tour).toBeVisible();
      // It is the tutorial: the pinned footer is present.
      await expect(tour.getByRole("button", { name: "Skip tour" })).toBeVisible();
    });

    // Contract (2): Next advances steps and the position updates — pinned to
    // the landed copy ("Introduction" → "Step {n} of 10").
    test("Next advances the steps and the position updates", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = tourDialog(page);
      await expect(tour).toContainText("Introduction");
      await tour.getByRole("button", { name: "Next" }).click();
      await expect(tour).toContainText("Step 1 of 10");
      await tour.getByRole("button", { name: "Next" }).click();
      await expect(tour).toContainText("Step 2 of 10");
    });

    // Contract (3): the buyers step's "Go to Buyers" navigates to /en/buyers
    // and the tutorial is closed.
    test("the buyers step's Go to Buyers navigates to /en/buyers and closes the tutorial", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = tourDialog(page);
      await expect(tour).toBeVisible();
      // Steps are pinned introduction → 1 Buyers → 2 Styles.
      await tour.getByRole("button", { name: "Next" }).click();
      await expect(stepButton(page, "Buyers")).toHaveAttribute("aria-current", "step");
      // Plain <a href> with an onClick close: full navigation, tutorial gone.
      await tour.getByRole("link", { name: "Go to Buyers" }).click();
      await page.waitForURL("**/en/buyers");
      await expect(tourDialog(page)).toBeHidden();
    });

    // Contract (4): Skip sets the flag — after skip, a reload does NOT
    // re-open the tutorial.
    test("Skip tour sets the flag: a reload does not re-open the tutorial", async ({ page }) => {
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

    // Contract (5): the Tutorial entry re-opens the tutorial after it was
    // dismissed (the flag never blocks reopen — review focus #2).
    test("the Tutorial entry re-opens the tutorial after it was dismissed", async ({ page }) => {
      await gotoFirstRunDashboard(page);
      const tour = tourDialog(page);
      await expect(tour).toBeVisible();
      await tour.getByRole("button", { name: "Skip tour" }).click();
      await expect(tour).toBeHidden();
      // The entry lives at the bottom of the sidebar, not in the header.
      await expect(page.getByRole("banner").getByRole("button", { name: "Open the guided tour" })).toHaveCount(0);
      await tutorialEntry(page).click();
      await expect(tourDialog(page)).toBeVisible();
    });

    // Close-out pin (costing ledger LOOP-OBS-1: "a fresh document right after a
    // locale switch re-opened the tour"). rmg-tour-done is one origin-wide flag —
    // it must not depend on the locale — so a dismissed tour stays dismissed across
    // the switch in BOTH directions, through the header's own link and through fresh
    // documents. Each run starts from a genuinely first-run context: the flag is
    // cleared, the tutorial auto-opens, is dismissed once, then never comes back.
    for (const [from, to, names] of [
      ["en", "bn", { skip: "Skip tour", switchTo: /বাংলা/, heading: "ড্যাশবোর্ড" }],
      ["bn", "en", { skip: "ট্যুর বাদ দিন", switchTo: /^EN(\s|$)/, heading: "Dashboard" }],
    ] as const) {
      test(`a dismissed tutorial stays closed across a locale switch (${from} → ${to})`, async ({ page }) => {
        await page.goto(`/${from}/dashboard`);
        await page.evaluate((key) => localStorage.removeItem(key), FLAG_KEY);
        await page.reload();
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByRole("dialog")).toBeVisible(); // first run: the tutorial auto-opens
        await page.getByRole("button", { name: names.skip }).click();
        await expect(page.getByRole("dialog")).toBeHidden();
        expect(await page.evaluate((key) => localStorage.getItem(key), FLAG_KEY)).not.toBeNull();

        // The header's language switch (soft navigation)...
        await page.getByRole("banner").getByRole("link", { name: names.switchTo }).click();
        await page.waitForURL(`**/${to}/dashboard`);
        await expect(page.getByRole("heading", { name: names.heading })).toBeVisible();
        await expect(page.getByRole("status")).toBeHidden();
        await expect(page.getByRole("dialog")).toHaveCount(0);

        // ...and fresh documents right behind it must not bring the tutorial back.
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

  test.describe("opened from the sidebar as admin", () => {
    test.use({ storageState: STATE_FILE });

    test("the entry sits at the bottom of the sidebar and opens the journey at its introduction", async ({ page }) => {
      await openTutorial(page);
      const tour = tourDialog(page);
      await expect(tour.getByRole("heading", { name: "How this app works" })).toBeVisible();
      await expect(tour).toContainText("Introduction");
      // Introduction + ten numbered steps + wrap-up.
      await expect(tour.getByRole("list", { name: "Steps" }).getByRole("listitem")).toHaveCount(12);
    });

    test("an admin can do every step, and each step offers its screen", async ({ page }) => {
      await openTutorial(page);
      const tour = tourDialog(page);
      for (const [title, href, cta] of JOURNEY) {
        await stepButton(page, title).click();
        await expect(stepButton(page, title)).toHaveAttribute("aria-current", "step");
        await expect(tour.getByText("Your role can do this step.")).toBeVisible();
        await expect(tour.getByRole("link", { name: cta })).toHaveAttribute("href", href);
      }
    });

    test("arrow keys walk the step list", async ({ page }) => {
      await openTutorial(page);
      await stepButton(page, "Buyers").focus();
      await page.keyboard.press("ArrowDown");
      await expect(stepButton(page, "Styles")).toHaveAttribute("aria-current", "step");
      await expect(stepButton(page, "Styles")).toBeFocused();
      await page.keyboard.press("ArrowUp");
      await expect(stepButton(page, "Buyers")).toBeFocused();
    });

    test("the wrap-up hands over to the Your role view", async ({ page }) => {
      await openTutorial(page);
      const tour = tourDialog(page);
      await stepButton(page, "You know the flow").click();
      await tour.getByRole("button", { name: "See what my role can do" }).click();
      await expect(tour.getByRole("heading", { name: "Your role: Admin" })).toBeVisible();
      await expect(viewTab(page, "Your role")).toHaveAttribute("aria-pressed", "true");
    });

    test("Escape closes the tutorial and returns focus to the Tutorial entry", async ({ page }) => {
      await openTutorial(page);
      await page.keyboard.press("Escape");
      await expect(tourDialog(page)).toBeHidden();
      await expect(tutorialEntry(page)).toBeFocused();
    });

    test("the open tutorial covers the page header", async ({ page }) => {
      // The modal opens inside the sticky sidebar, which is its own stacking layer; the sticky
      // page header (search box, language, theme, account) must not stay above the overlay.
      await openTutorial(page);
      const box = await page.getByRole("searchbox").boundingBox();
      expect(box).not.toBeNull();
      const covered = await page.evaluate(
        ([x, y]) => {
          const dialog = document.querySelector<HTMLElement>('[role="dialog"][aria-modal="true"]');
          const hit = document.elementFromPoint(x, y);
          return dialog !== null && hit !== null && dialog.parentElement!.contains(hit);
        },
        [box!.x + box!.width / 2, box!.y + box!.height / 2],
      );
      expect(covered).toBe(true);
    });
  });

  test.describe("as a merchandiser", () => {
    test("steps another role does are marked and explained", async ({ page }) => {
      await signInAs(page, "Merchandiser");
      await openTutorial(page);
      const tour = tourDialog(page);

      // A step the role can only watch: said in words, the screen still offered.
      await stepButton(page, "Approve the style").click();
      await expect(stepButton(page, "Approve the style")).toHaveAccessibleName(
        /Approve the style.*you can view$/,
      );
      await expect(stepButton(page, "Orders")).toHaveAccessibleName(/Orders.*you do it$/);
      await expect(
        tour.getByText("Another role does this step. You can open the screen to follow along."),
      ).toBeVisible();
      await expect(tour.getByRole("link", { name: "Go to Styles" })).toBeVisible();

      // Both demo roles hold every step's read grant (PermissionCatalogue), so no seeded sign-in
      // reaches the "cannot even open" sentence; stepAccess pins that branch in tutorial.test.ts.
      // Cost sheets is a step this role does (cst.costing.create): the first-person sentence, and
      // the link.
      await stepButton(page, "Cost sheets").click();
      await expect(tour.getByText("Your role can do this step.")).toBeVisible();
      await expect(tour.getByRole("link", { name: "Go to Costing" })).toBeVisible();
      await expect(tour.getByText("Another role does this step.", { exact: true })).toHaveCount(0);

      // A step the role does: back to the first-person sentence.
      await stepButton(page, "Orders").click();
      await expect(tour.getByText("Your role can do this step.")).toBeVisible();
      await expect(tour.getByRole("link", { name: "Go to Orders" })).toBeVisible();
    });

    test("Your role ticks only what the role holds", async ({ page }) => {
      await signInAs(page, "Merchandiser");
      await openTutorial(page);
      const tour = tourDialog(page);
      await viewTab(page, "Your role").click();
      await expect(tour.getByRole("heading", { name: "Your role: Merchandiser" })).toBeVisible();

      const approverOnly = tour.getByRole("listitem").filter({ hasText: "Approve styles" });
      await expect(approverOnly.getByRole("link")).toHaveCount(0);
      await expect(approverOnly).toContainText("Not allowed for your role");

      const held = tour.getByRole("listitem").filter({ hasText: "Create styles" });
      await expect(held.getByRole("link", { name: "Open Create styles" })).toHaveAttribute("href", "/en/styles/new");
    });
  });

  test.describe("on a phone", () => {
    test.use({ storageState: STATE_FILE, viewport: { width: 390, height: 844 } });

    test("the drawer carries the Tutorial entry at its bottom", async ({ page }) => {
      await page.goto("/en/dashboard");
      await expect(page.getByRole("status")).toBeHidden();
      await page.getByRole("button", { name: "Open menu" }).click();
      const drawer = page.locator("#mobile-nav-drawer");
      const entry = drawer.getByRole("button", { name: "Tutorial" });
      await expect(entry).toBeVisible();
      // Last focusable of the drawer: everything else sits above it.
      expect(
        await drawer.evaluate(
          (el, name) => {
            const focusables = Array.from(el.querySelectorAll<HTMLElement>("button:not([disabled]), a[href]"));
            return focusables.at(-1)?.textContent?.trim() === name;
          },
          "Tutorial",
        ),
      ).toBe(true);

      await entry.click();
      await expect(tourDialog(page)).toBeVisible();
      await expect(tourDialog(page).getByRole("heading", { name: "How this app works" })).toBeVisible();
      await page.keyboard.press("Escape");
      await expect(tourDialog(page)).toBeHidden();
      // The drawer is still open underneath, and focus is back on its Tutorial entry.
      await expect(drawer).toBeVisible();
      await expect(entry).toBeFocused();
    });
  });
});
