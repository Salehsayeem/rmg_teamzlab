import { expect, test } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STATE_FILE } from "./harness";

/** Wave-1 a11y gate (roadmap rider): axe sweep of the new screens in both locales —
 * no Serious/Critical violations under wcag2a/wcag2aa/wcag21aa (incl. contrast). */
const PAGES = [
  "/en/dashboard",
  "/en/buyers",
  "/en/materials",
  "/en/materials/new",
  "/en/users",
  "/en/audit",
  "/en/facilities",
  "/en/account",
  "/bn/dashboard",
  "/bn/materials",
  "/bn/users",
  "/bn/audit",
  "/bn/facilities",
  "/bn/account",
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
});
