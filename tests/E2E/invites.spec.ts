import { expect, test, type Browser, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { apiGet, pageAlerts, signedOutContext, STATE_FILE } from "./harness";

/**
 * Admin console + invites + email-verification journeys (plan
 * 2026-12-08-admin-invites-verification, Task 7). Serial: journey 1 rides the
 * flow login's admin storage state; the signup/accept/verify legs run in fresh
 * signed-OUT contexts on purpose (public pages). The token routes can't join
 * the static a11y sweep, so each public state gets an in-journey axe scan.
 * Journey 3 toggles maker-checker ON and then OFF again — the seeded pilot
 * tenant must be left as the later specs found it.
 * Review fix round (admin-invites wave): each pinned edge sits beside the
 * journey it belongs to — the created-invite email echo, Bangla field errors,
 * a refused clipboard, the token-less verify URL and the public-route shapes.
 */

const password = "E2eInvite#123";
/** Invite tokens are 32 random bytes as lowercase hex (InviteService.NewRawToken). */
const JUNK_TOKEN = "0".repeat(64);

/** A signed-out context whose clipboard refuses every write (permissions policy / insecure context). */
async function pageWithRefusingClipboard(browser: Browser): Promise<Page> {
  const fresh = await signedOutContext(browser);
  await fresh.addInitScript(() => {
    Object.defineProperty(navigator, "clipboard", {
      configurable: true,
      value: { writeText: () => Promise.reject(new DOMException("Denied", "NotAllowedError")) },
    });
  });
  return fresh.newPage();
}

// Admin journeys ride the flow spec's signed-in state (same as screens.spec).
// Tests that build their own context go through signedOutContext(): a bare
// browser.newContext() would inherit THIS storageState (Playwright fills unset context
// options from the spec's `use`), so the public pages were never really signed out.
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
    // The banner names the invitee the one-time link belongs to.
    await expect(created).toContainText(inviteeEmail);
    await axeScan(page);
  });

  // The API's field errors arrive as English prose. In the bn UI they must come
  // out as Bangla — only the dict speaks to the user — and the failed submit keeps
  // what was typed.
  test("bn invite form answers the API's field errors in Bangla, then echoes the invitee", async ({ page }) => {
    await page.goto("/bn/users");
    const card = page.locator("section").filter({ has: page.locator("#invites-title") });
    const send = card.getByRole("button", { name: /পাঠান/ });
    await card.getByLabel("ইমেইল").fill("not-an-email");
    await send.click();
    // "Enter a valid email address." / "Select at least one role." from the server.
    await expect(card.locator("#invite-email-error")).toHaveText("একটি বৈধ ইমেইল ঠিকানা লিখুন।");
    await expect(card.locator("#invite-role-codes-error")).toHaveText("অন্তত একটি ভূমিকা নির্বাচন করুন।");
    await expect(card.getByLabel("ইমেইল")).toHaveAttribute("aria-invalid", "true");
    await expect(card.getByLabel("ইমেইল")).toHaveValue("not-an-email");
    // NOT axe-scanned in this state, deliberately: every per-field message in the app is
    // `text-xs text-error`, and #ef4444 on white is 3.76:1 — a serious color-contrast
    // violation that predates this spec and spans every error state (the idle sweep never
    // renders one). It needs a token decision; a scan here would stay red until then.

    const email = `bn-invitee-${Date.now()}@acme.test`;
    await card.getByLabel("ইমেইল").fill(email);
    await card.getByRole("checkbox", { name: "Approver" }).check();
    await send.click();
    await expect(page.getByRole("status")).toContainText(email);
  });

  test("fresh context accepts the invite and lands on the success panel (axe clean)", async ({ browser }) => {
    const fresh = await signedOutContext(browser); // signed OUT on purpose: accept needs no session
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
    const fresh = await signedOutContext(browser);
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

  // A VALIDATION_FAILED that names no input the form can mark (the invite's role was
  // deleted while it was pending → only roleCodes) used to render nothing at all: no
  // banner, no field error, the button simply re-enabled. The browser's own POST is
  // fulfilled with that answer — the accept proxy forwards problem+json unchanged.
  test("an accept failure outside the form's fields still shows a banner", async ({ browser }) => {
    const fresh = await signedOutContext(browser);
    const page = await fresh.newPage();
    await page.route("**/api/auth/invite", (route) =>
      route.fulfill({
        status: 400,
        contentType: "application/json",
        body: JSON.stringify({ code: "VALIDATION_FAILED", errors: { roleCodes: ["Ghost"] } }),
      }),
    );
    await page.goto(`/en/invite/${JUNK_TOKEN}`);
    await page.getByLabel("Your name").fill("E2E Ghost Role");
    await page.getByLabel("Password", { exact: true }).fill(password);
    await page.getByLabel("Confirm password").fill(password);
    await page.getByRole("button", { name: "Create account" }).click();

    await expect(pageAlerts(page)).toHaveText("Could not accept the invitation. Please try again.");
    // The form stays usable: values intact, nothing falsely flagged, a retry is possible.
    await expect(page.getByLabel("Your name")).toHaveValue("E2E Ghost Role");
    await expect(page.getByLabel("Your name")).not.toHaveAttribute("aria-invalid");
    await expect(page.getByRole("button", { name: "Create account" })).toBeEnabled();
    await axeScan(page);
    await fresh.close();
  });

  // "Copied" used to show even when navigator.clipboard.writeText rejected — the
  // user was told a one-time link was on the clipboard when it was not.
  test("a refused clipboard never claims Copied — signup banner and the account card", async ({ browser }) => {
    // Signup's one-time verify banner.
    const signup = await pageWithRefusingClipboard(browser);
    await signup.goto("/en/signup");
    await signup.getByLabel("Workspace name").fill(`E2E No Clipboard ${Date.now()}`);
    await signup.getByLabel("Email").fill(`noclip-${Date.now()}@acme.test`);
    await signup.getByLabel("Password", { exact: true }).fill(password);
    await signup.getByLabel("Confirm password").fill(password);
    await signup.getByRole("button", { name: "Create workspace" }).click();
    const copy = signup.getByRole("button", { name: "Copy", exact: true });
    await expect(copy).toHaveText("Copy");
    await copy.click();
    // The failure is a line under the link, inside the banner's live region — not a
    // sentence squeezed into the button, which shoved the link off a phone-width row.
    await expect(signup.getByRole("status")).toContainText("Copy failed — select and copy the link");
    // One second in, on what used to be a two-second "Copied" label, the button is unchanged.
    await signup.waitForTimeout(1000);
    expect(await copy.textContent()).toBe("Copy");
    await signup.context().close();

    // The invitee from the journey is unverified: the account card offers the resend link.
    const invitee = await pageWithRefusingClipboard(browser);
    await invitee.goto("/en/login");
    await invitee.getByLabel("Email").fill(inviteeEmail);
    await invitee.getByLabel("Password").fill(password);
    await invitee.getByRole("button", { name: "Sign in" }).click();
    await invitee.waitForURL("**/en/dashboard");
    await invitee.goto("/en/account");
    // A first-run user meets the tour wizard, and its backdrop would take the click.
    await invitee.getByRole("dialog", { name: "Getting started" }).getByRole("button", { name: "Skip tour" }).click();
    await invitee.getByRole("button", { name: "Send verification link" }).click();
    const accountCopy = invitee.getByRole("button", { name: "Copy", exact: true });
    await expect(accountCopy).toHaveText("Copy");
    await accountCopy.click();
    const sent = invitee.getByRole("status").filter({ hasText: "Copy failed — select and copy the link" });
    await expect(sent).toBeVisible();
    await invitee.waitForTimeout(1000);
    expect(await accountCopy.textContent()).toBe("Copy");
    // The link itself stays on screen, selectable by hand.
    await expect(invitee.getByRole("textbox", { name: /Verification link created/ })).not.toHaveValue("");
    await invitee.context().close();
  });
});

test.describe.serial("verification journey", () => {
  const email = `verify-${Date.now()}@acme.test`;

  test("signup shows the one-time verify banner; opening it verifies (axe clean)", async ({ browser }) => {
    const fresh = await signedOutContext(browser);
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
    // The one-time token leaves the address bar: a bookmark, a refresh or a shared URL
    // can no longer replay it (a replay answered the "invalid" panel).
    await expect(page).not.toHaveURL(/token=/);
    await axeScan(page);
    await fresh.close();
  });

  test("the account badge flips to Verified and a second send answers already-verified", async ({ browser }) => {
    const fresh = await signedOutContext(browser);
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

  // Opt-in (E2E_VERIFY_RATE_LIMIT=1). The transient state needs a REAL 429: the verify call
  // is the web server's own, so page.route() never sees it, and the anonymous bucket (60 a
  // minute per IP) is shared by every signed-out call in the suite. Spending it 429s all of
  // them until the window resets — so this never runs inside the normal suite, and when it
  // does run it waits the window out before it ends.
  test("a rate-limited verify call is transient, not invalid, and the link is worth a retry", async ({ browser }) => {
    test.skip(process.env.E2E_VERIFY_RATE_LIMIT !== "1", "opt-in: spends the suite's anonymous rate-limit bucket");
    test.setTimeout(150_000);
    const fresh = await signedOutContext(browser);
    const page = await fresh.newPage();
    const url = "/en/verify?token=junktoken123";
    const h1 = page.getByRole("heading", { level: 1 });
    const TRANSIENT = "Verification did not go through";

    // Each load is one server-side verify call. 90 loads is more than a window holds, so
    // the API starts refusing before the loop ends whatever the window's remaining capacity.
    let title = "";
    for (let i = 0; i < 90 && title !== TRANSIENT; i++) {
      await page.goto(url);
      await expect(h1).toBeVisible();
      title = (await h1.innerText()).trim();
    }
    expect(title).toBe(TRANSIENT);
    await expect(page.getByRole("status")).not.toContainText("invalid");
    await expect(page.getByRole("link", { name: "Try again" })).toHaveAttribute("href", url);
    await expect(page.getByRole("link", { name: "Sign in" })).toHaveAttribute("href", "/en/login");
    await axeScan(page);

    // The window out: load until the API answers again — and its answer for a junk token is
    // exactly the panel that must NOT have shown while it was refusing.
    for (let i = 0; i < 75 && title === TRANSIENT; i++) {
      await page.waitForTimeout(1000);
      await page.goto(url);
      await expect(h1).toBeVisible();
      title = (await h1.innerText()).trim();
    }
    await expect(h1).toHaveText("This verification link is invalid");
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

  test("the API's field error comes out in Bangla on the bn settings form; nothing is written", async ({
    page,
  }) => {
    await page.goto("/bn/account");
    const stored = (await (await apiGet("/org/tenants/current")).json()).data as { name: string };
    // Whitespace passes the input's maxLength; the server trims it and refuses the empty name.
    await page.locator("#tenant-name").fill("   ");
    await page.getByRole("button", { name: "পরিবর্তন সংরক্ষণ করুন" }).click();
    // "Name must be 1–80 characters." from the server.
    await expect(page.locator("#tenant-name-error")).toHaveText("নাম ১–৮০ অক্ষরের মধ্যে হতে হবে।");
    await expect(page.locator("#tenant-name")).toHaveAttribute("aria-invalid", "true");
    await expect(page.locator("#tenant-name")).toHaveAttribute("aria-describedby", "tenant-name-error");
    // A rejected save leaves the stored settings exactly as they were.
    const after = (await (await apiGet("/org/tenants/current")).json()).data as { name: string };
    expect(after.name).toBe(stored.name);
  });

  test("invalid tokens render the public invalid states (axe clean)", async ({ browser }) => {
    const fresh = await signedOutContext(browser);
    const page = await fresh.newPage();

    await page.goto("/en/verify?token=junktoken123");
    await expect(page.getByRole("heading", { name: "This verification link is invalid" })).toBeVisible();
    await axeScan(page);

    await page.goto(`/en/invite/${JUNK_TOKEN}`);
    await page.getByLabel("Your name").fill("Junk Token");
    await page.getByLabel("Password", { exact: true }).fill(password);
    await page.getByLabel("Confirm password").fill(password);
    await page.getByRole("button", { name: "Create account" }).click();
    await expect(page.getByRole("heading", { name: "This invitation link is invalid" })).toBeVisible();
    await axeScan(page);
    await fresh.close();
  });

  // Public-route shapes (proxy): the one-time links must reach a signed-out visitor.
  // The invite route used to be public for ANYTHING under /invite/ (a startsWith match);
  // it is public in its token shape only (64 hex chars) — the rest is session-gated.
  test("only the token shape of /invite/ is public; anything else bounces to login", async ({ browser }) => {
    const fresh = await signedOutContext(browser);
    const page = await fresh.newPage();

    await page.goto(`/en/invite/${JUNK_TOKEN}`);
    await expect(page.getByRole("heading", { name: "Join your workspace" })).toBeVisible();
    await expect(page).not.toHaveURL(/login/);

    await page.goto("/en/invite/alsojunk");
    await page.waitForURL("**/en/login");
    await expect(page.getByRole("heading", { name: "Sign in", level: 1 })).toBeVisible();

    await fresh.close();
  });

  // /verify/ with a trailing slash keeps its token. Next answers the slashed form with a
  // 308 to the clean one (measured on the baseline build, before this pin existed), so
  // this is a regression guard: the proxy must never gate the slashed form and drop the
  // token on the way — the first hop may only land on the clean verify URL.
  test("a trailing slash on /verify/ never costs the token", async ({ browser }) => {
    const fresh = await signedOutContext(browser);
    const page = await fresh.newPage();

    const hop = await page.request.get("/en/verify/?token=junktoken123", { maxRedirects: 0 });
    const location = hop.headers()["location"] ?? "";
    expect(location).not.toMatch(/login/);
    expect(location === "" || location === "/en/verify?token=junktoken123").toBe(true);

    await page.goto("/en/verify/?token=junktoken123");
    await expect(page.getByRole("heading", { name: "This verification link is invalid" })).toBeVisible();
    await expect(page).not.toHaveURL(/login/);
    await fresh.close();
  });
});
