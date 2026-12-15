import { expect, test, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STATE_FILE } from "./harness";

/**
 * Admin console + invites + email-verification journeys (plan
 * 2026-12-08-admin-invites-verification, Task 7). Serial: journey 1 rides the
 * flow login's admin storage state; the signup/accept/verify legs run in fresh
 * signed-OUT contexts on purpose (public pages). The token routes can't join
 * the static a11y sweep, so each public state gets an in-journey axe scan.
 * Journey 3 toggles maker-checker ON and then OFF again — the seeded pilot
 * tenant must be left as the later specs found it.
 */

const password = "E2eInvite#123";

// Admin journeys ride the flow spec's signed-in state (same as screens.spec);
// tests that build their own browser.newContext() stay fresh on purpose.
test.use({ storageState: STATE_FILE });

/** Serious/critical axe violations fail; moderate ones are tracked by the sweep wave. */
async function axeScan(page: Page) {
  const results = await new AxeBuilder({ page }).analyze();
  expect(
    results.violations.filter((v) => v.impact === "serious" || v.impact === "critical"),
    JSON.stringify(results.violations.map((v) => ({ id: v.id, impact: v.impact }))),
  ).toEqual([]);
}

test.describe.serial("invite journey", () => {
  let acceptUrl = "";
  const inviteeEmail = `invitee-${Date.now()}@acme.test`;

  test("admin creates an invite; the one-time accept link surfaces on the Users screen", async ({ page }) => {
    await page.goto("/en/users");
    const card = page.locator("section").filter({ has: page.locator("#invites-title") });
    await card.getByLabel("Email").fill(inviteeEmail);
    await card.getByRole("checkbox", { name: "Merchandiser" }).check();
    await card.getByRole("button", { name: "Send invite" }).click();

    const created = page.getByRole("status");
    await expect(created).toBeVisible();
    acceptUrl = await created.locator("input[readonly]").inputValue();
    expect(acceptUrl).toContain("/invite/");
    await axeScan(page);
  });

  test("fresh context accepts the invite and lands on the success panel (axe clean)", async ({ browser }) => {
    const fresh = await browser.newContext(); // signed OUT on purpose — accept needs no session
    const page = await fresh.newPage();
    await page.goto(acceptUrl);
    await expect(page.getByRole("heading", { name: "Join your workspace" })).toBeVisible();
    await axeScan(page);

    await page.getByLabel("Your name").fill("E2E Invitee");
    await page.getByLabel("Password", { exact: true }).fill(password);
    await page.getByLabel("Confirm password").fill(password);
    await page.getByRole("button", { name: "Create account" }).click();
    await expect(page.getByRole("heading", { name: "Account created" })).toBeVisible();
    await fresh.close();
  });

  test("accept issues no session; the new user shows Unverified in the admin's list", async ({ browser }) => {
    const fresh = await browser.newContext();
    const page = await fresh.newPage();
    await page.goto(acceptUrl);
    await page.getByLabel("Your name").fill("E2E Again");
    await page.getByLabel("Password", { exact: true }).fill(password);
    await page.getByLabel("Confirm password").fill(password);
    await page.getByRole("button", { name: "Create account" }).click();
    await expect(page.getByRole("heading", { name: "This invitation link is invalid" })).toBeVisible();
    await expect(page).not.toHaveURL(/dashboard/); // reuse → invalid panel, no session artifacts
    await axeScan(page);
    await fresh.close();

    const admin = await browser.newContext({ storageState: STATE_FILE });
    const apage = await admin.newPage();
    await apage.goto("/en/users");
    const row = apage.locator("tr").filter({ hasText: inviteeEmail });
    await expect(row).toContainText("E2E Invitee");
    await expect(row).toContainText("Unverified");
    await admin.close();
  });
});

test.describe.serial("verification journey", () => {
  const email = `verify-${Date.now()}@acme.test`;

  test("signup shows the one-time verify banner; opening it verifies (axe clean)", async ({ browser }) => {
    const fresh = await browser.newContext();
    const page = await fresh.newPage();
    await page.goto("/en/signup");
    await page.getByLabel("Workspace name").fill(`E2E Verify Wave ${Date.now()}`);
    await page.getByLabel("Email").fill(email);
    await page.getByLabel("Password", { exact: true }).fill(password);
    await page.getByLabel("Confirm password").fill(password);
    await page.getByRole("button", { name: "Create workspace" }).click();

    const banner = page.getByRole("status");
    await expect(banner).toBeVisible();
    const verifyUrl = await banner.locator("input[readonly]").inputValue();
    expect(verifyUrl).toContain("/verify?token=");
    await axeScan(page);

    await page.goto(verifyUrl); // same context is fine: verify is public
    await expect(page.getByRole("heading", { name: "Email verified" })).toBeVisible();
    await axeScan(page);
    await fresh.close();
  });

  test("the account badge flips to Verified and a second send answers already-verified", async ({ browser }) => {
    const fresh = await browser.newContext();
    const page = await fresh.newPage();
    await page.goto("/en/login");
    await page.getByLabel("Email").fill(email);
    await page.getByLabel("Password").fill(password);
    await page.getByRole("button", { name: "Sign in" }).click();
    await page.waitForURL("**/en/dashboard");

    await page.goto("/en/account");
    const send = page.getByRole("button", { name: "Send verification link" });
    await expect(send).toBeHidden(); // the badge reads the caller's own row (5R-b)
    await expect(page.getByText("already verified").first()).toBeVisible();

    // A verified user's resend is UI-unreachable (button hidden by design); the
    // ALREADY_VERIFIED branch remains for the loaded-stale-page race, integration-covered.
    await fresh.close();
  });
});

test.describe.serial("tenant settings journey", () => {
  test("admin toggles maker-checker; the audit viewer records org.tenant.settings.updated", async ({ page }) => {
    await page.goto("/en/account");
    await expect(page.getByRole("heading", { name: "Workspace settings" })).toBeVisible();

    const makerChecker = page.getByRole("checkbox", { name: "Maker–checker approval" });
    await makerChecker.check();
    await page.getByRole("button", { name: "Save changes" }).click();
    await expect(page.getByText("Workspace settings saved.")).toBeVisible();

    await page.goto("/en/audit");
    await expect(page.getByText("org.tenant.settings.updated").first()).toBeVisible();

    // Restore the pilot tenant so later specs find it unchanged (two audit rows total).
    await page.goto("/en/account");
    await page.getByRole("checkbox", { name: "Maker–checker approval" }).uncheck();
    await page.getByRole("button", { name: "Save changes" }).click();
    await expect(page.getByText("Workspace settings saved.")).toBeVisible();
  });

  test("invalid tokens render the public invalid states (axe clean)", async ({ browser }) => {
    const fresh = await browser.newContext();
    const page = await fresh.newPage();

    await page.goto("/en/verify?token=junktoken123");
    await expect(page.getByRole("heading", { name: "This verification link is invalid" })).toBeVisible();
    await axeScan(page);

    await page.goto("/en/invite/alsojunk");
    await page.getByLabel("Your name").fill("Junk Token");
    await page.getByLabel("Password", { exact: true }).fill(password);
    await page.getByLabel("Confirm password").fill(password);
    await page.getByRole("button", { name: "Create account" }).click();
    await expect(page.getByRole("heading", { name: "This invitation link is invalid" })).toBeVisible();
    await axeScan(page);
    await fresh.close();
  });
});
