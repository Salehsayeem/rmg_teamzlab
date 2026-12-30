import { expect, test } from "@playwright/test";
import { apiGet, apiPut, envelope, STATE_FILE } from "./harness";

/**
 * Locale negotiation (proxy): bare paths pick the rmg_lang cookie, else the
 * signed-in tenant's defaultLocale, else en. /[lang] URLs never change, so
 * bookmarks and the API's dev-mode links are untouched. Runs after flow.spec
 * (alphabetical order) so the admin storage state exists.
 */

type TenantSettings = { name: string; defaultLocale: string; requireMakerChecker: boolean };

test.describe("locale negotiation", () => {
  test("anonymous bare path lands in en", async ({ browser }) => {
    const fresh = await browser.newContext(); // no cookies on purpose
    const page = await fresh.newPage();
    await page.goto("/");
    await expect(page).toHaveURL(/\/en\//);
    await fresh.close();
  });

  test("the language switch persists: bn survives a bare landing", async ({ browser }) => {
    // The switcher lives in the session shell (public pages have none yet —
    // flagged as follow-up), so this rides the admin state like the shell tests.
    const admin = await browser.newContext({ storageState: STATE_FILE });
    const page = await admin.newPage();
    await page.goto("/en/dashboard");
    await page.getByRole("link", { name: /বাংলা/ }).click();
    await page.waitForURL("**/bn/dashboard");
    await page.goto("/"); // bare again — the cookie picks bn
    await expect(page).toHaveURL(/\/bn\/dashboard/);
    await admin.close();
  });

  test("the public auth pages carry the switch: login and signup flip in place", async ({ browser }) => {
    const fresh = await browser.newContext(); // anonymous on purpose
    const page = await fresh.newPage();
    await page.goto("/en/login");
    await page.getByRole("link", { name: /বাংলা/ }).click();
    await page.waitForURL("**/bn/login");
    await page.getByRole("link", { name: /^EN(\s|$)/ }).click();
    await page.waitForURL("**/en/login");

    await page.goto("/en/signup");
    await page.getByRole("link", { name: /বাংলা/ }).click();
    await page.waitForURL("**/bn/signup");
    // The cookie survived the flips: a bare landing follows it (an anonymous
    // visitor is then bounced to that locale's login).
    await page.goto("/");
    await expect(page).toHaveURL(/\/bn\/login/);
    await fresh.close();
  });

  test("signed-in without a cookie lands in the tenant defaultLocale (flipped + restored)", async ({ browser }) => {
    const admin = await browser.newContext({ storageState: STATE_FILE });
    const page = await admin.newPage();

    await page.goto("/"); // seeded tenant defaults to en
    await expect(page).toHaveURL(/\/en\/dashboard/);

    const current = await envelope<TenantSettings>(await apiGet("/org/tenants/current"));
    await apiPut("/org/tenants/current", {
      name: current.name,
      defaultLocale: "bn",
      requireMakerChecker: current.requireMakerChecker,
    });
    await page.goto("/");
    await expect(page).toHaveURL(/\/bn\/dashboard/);

    // Restore the seeded tenant so later runs find it unchanged.
    await apiPut("/org/tenants/current", {
      name: current.name,
      defaultLocale: current.defaultLocale,
      requireMakerChecker: current.requireMakerChecker,
    });
    await admin.close();
  });
});
