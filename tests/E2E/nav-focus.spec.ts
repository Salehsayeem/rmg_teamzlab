import { expect, test, type Page } from "@playwright/test";
import { saveStateTourDismissed, STATE_FILE } from "./harness";

/**
 * MobileNav drawer focus contract (parked-minors pin, mobile 390×844): the
 * header hamburger opens the drawer, Tab wraps inside it while it is open
 * (never lands outside #mobile-nav-drawer), and Escape closes it with focus
 * restored to the trigger. Runs standalone — its own UI login writes the
 * storage state (flow.spec's copy only exists in a full-suite run).
 */

const ADMIN = { email: "admin@tzl.demo", password: "Admin#12345" };

async function gotoDashboard(page: Page): Promise<void> {
  await page.goto("/en/dashboard");
  // Streaming tiles settle once the reads land (flow.spec's convention).
  await expect(page.getByRole("status")).toBeHidden();
}

async function openDrawer(page: Page): Promise<void> {
  await gotoDashboard(page);
  await page.getByRole("button", { name: "Open menu" }).click();
  await expect(page.locator("#mobile-nav-drawer")).toBeVisible();
}

test.describe("mobile nav drawer focus contract", () => {
  // Not describe.serial: the trap pin must stay RED without skipping the
  // Escape pin. workers:1 (config) keeps declaration order, so the login
  // below still writes the storage state before the mobile tests read it.
  test.describe("signed in on the dashboard", () => {
    test("login via UI reaches the dashboard", async ({ page }) => {
      await page.goto("/en/login");
      await page.getByLabel("Email").fill(ADMIN.email);
      await page.getByLabel("Password").fill(ADMIN.password);
      await page.getByRole("button", { name: "Sign in" }).click();

      await page.waitForURL("**/en/dashboard");
      await expect(page.getByRole("status")).toBeHidden();
      // R-TW-3: preset rmg-tour-done so the wizard never overlays these pages.
      await saveStateTourDismissed(page);
    });

    test.describe("at a mobile viewport", () => {
      test.use({ storageState: STATE_FILE, viewport: { width: 390, height: 844 } });

      test("hamburger opens the drawer", async ({ page }) => {
        await gotoDashboard(page);
        const trigger = page.getByRole("button", { name: "Open menu" });
        await expect(trigger).toHaveAttribute("aria-expanded", "false");
        await trigger.click();
        await expect(page.locator("#mobile-nav-drawer")).toBeVisible();
        await expect(trigger).toHaveAttribute("aria-expanded", "true");
      });

      // The parked bug (Task 1 owns the fix): at BASE focus escapes to the page
      // behind the overlay — this assertion is RED until the trap lands.
      test("Tab from the last link moves into the drawer's footer controls", async ({ page }) => {
        await openDrawer(page);
        const drawer = page.locator("#mobile-nav-drawer");
        // The header hides tour/language/theme on phones; they live after the links
        // in the drawer (the language switch is a link too), so the nav's last link is
        // no longer the drawer's last link.
        const lastLink = drawer.getByRole("navigation").getByRole("link").last();
        await lastLink.focus();
        await page.keyboard.press("Tab");
        await expect(drawer.getByRole("button", { name: "Open the guided tour" })).toBeFocused();
        await page.keyboard.press("Shift+Tab");
        await expect(lastLink).toBeFocused();
      });

      test("Tab from the last focusable wraps back to the close button", async ({ page }) => {
        await openDrawer(page);
        const drawer = page.locator("#mobile-nav-drawer");
        const close = drawer.getByRole("button", { name: "Close menu" });
        // The drawer takes focus on open (autoFocus close button), so the Tab
        // below really starts from the drawer's last focusable (footer theme toggle).
        await expect(close).toBeFocused();
        await drawer.locator("button:enabled, a[href]").last().focus();
        await expect(drawer.getByRole("button", { name: "Toggle theme" })).toBeFocused();
        await page.keyboard.press("Tab");
        await expect(close).toBeFocused();
      });

      test("Escape closes the drawer and restores focus to the hamburger", async ({ page }) => {
        await openDrawer(page);
        const trigger = page.getByRole("button", { name: "Open menu" });
        const close = page.locator("#mobile-nav-drawer").getByRole("button", { name: "Close menu" });
        await expect(close).toBeFocused();
        await page.keyboard.press("Escape");
        await expect(page.locator("#mobile-nav-drawer")).toBeHidden();
        await expect(trigger).toHaveAttribute("aria-expanded", "false");
        await expect(trigger).toBeFocused();
      });
    });
  });

  // Wave-1 review fix pin: the perm-gated sidebar must keep its pinned column
  // styling (flex-col + 268px + border + background) at the xl desktop breakpoint.
  test.describe("desktop sidebar column", () => {
    test.use({ storageState: STATE_FILE });

    test("renders as the pinned bordered column", async ({ page }) => {
      await gotoDashboard(page);
      const style = await page.getByRole("complementary").evaluate((el) => {
        const s = getComputedStyle(el);
        return {
          dir: s.flexDirection,
          width: parseFloat(s.width),
          borderRight: s.borderRightWidth,
          background: s.backgroundColor,
        };
      });
      expect(style.dir).toBe("column");
      expect(style.width).toBe(268);
      expect(style.borderRight).not.toBe("0px");
      expect(style.background).not.toBe("rgba(0, 0, 0, 0)");
    });
  });
});
