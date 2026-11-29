import { expect, test } from "@playwright/test";
import { STATE_FILE } from "./harness";

/**
 * Wave-1 screen pins: one describe per new screen (account, materials, users,
 * audit, facilities), role/aria-based per house conventions. Runs after
 * flow.spec.ts (alphabetical, workers: 1) so the single UI login's storage
 * state exists — every test here rides it, tour-free.
 */

test.describe("account page", () => {
  test.use({ storageState: STATE_FILE });

  test("header avatar opens the account page with the session identity", async ({ page }) => {
    await page.goto("/en/dashboard");
    await page.getByRole("link", { name: "Account" }).click();
    await page.waitForURL("**/en/account");
    await expect(page.getByRole("heading", { name: "Account" })).toBeVisible();
    // Claims carried by the session JWT: name, email, roles, tenant.
    await expect(page.getByRole("definition").filter({ hasText: "admin@tzl.demo" })).toBeVisible();
    await expect(page.getByRole("definition").filter({ hasText: "TeamzLab Demo Ltd." })).toBeVisible();
    const rolesRow = page.locator("dl > div").filter({ hasText: "Roles" });
    await expect(rolesRow.getByRole("definition")).toHaveText("Admin");
  });

  test("bn account page renders Bangla labels", async ({ page }) => {
    await page.goto("/bn/account");
    await expect(page.getByRole("heading", { name: "অ্যাকাউন্ট" })).toBeVisible();
    await expect(page.getByRole("definition").filter({ hasText: "admin@tzl.demo" })).toBeVisible();
  });
});
