import { expect, test } from "@playwright/test";
import path from "node:path";
import { saveStateTourDismissed, STATE_FILE } from "./harness";

/**
 * Wave-1 screen pins: one describe per new screen (account, materials, users,
 * audit, facilities), role/aria-based per house conventions. Runs after
 * flow.spec.ts (alphabetical, workers: 1) so the single UI login's storage
 * state exists — the admin tests here ride it, tour-free. Two extra UI logins
 * (merchandiser, approver) write role-specific states for the perm-gating pins.
 */

const MERCH_STATE = path.join(__dirname, ".run", "state-merch.json");
const APPROVER_STATE = path.join(__dirname, ".run", "state-approver.json");

test.describe.serial("role sessions", () => {
  test("merchandiser quick sign-in writes its storage state", async ({ page }) => {
    await page.goto("/en/login");
    await page.getByRole("button", { name: "Merchandiser" }).click();
    await page.waitForURL("**/en/dashboard");
    await expect(page.getByRole("status")).toBeHidden();
    await saveStateTourDismissed(page, MERCH_STATE);
  });

  test("approver quick sign-in writes its storage state", async ({ page }) => {
    await page.goto("/en/login");
    await page.getByRole("button", { name: "Approver" }).click();
    await page.waitForURL("**/en/dashboard");
    await expect(page.getByRole("status")).toBeHidden();
    await saveStateTourDismissed(page, APPROVER_STATE);
  });
});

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

test.describe.serial("materials screens", () => {
  test.use({ storageState: STATE_FILE });

  test("nav link lists the seeded materials", async ({ page }) => {
    await page.goto("/en/dashboard");
    await page.getByRole("link", { name: "Materials" }).click();
    await page.waitForURL("**/en/materials");
    await expect(page.getByRole("heading", { name: "Materials", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "RM-FAB-01" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "RM-BTN-01" })).toBeVisible();
  });

  test("create material via the form lands back on the list", async ({ page }) => {
    await page.goto("/en/materials/new");
    await page.locator("#material-code").fill("MAT-E2E-01");
    await page.locator("#material-name").fill("E2E Buttons pack");
    await page.locator("#material-category").fill("Trims");
    await page.locator("#material-uom").selectOption({ label: "Piece (PC)" });
    await page.getByRole("button", { name: "Create material" }).click();
    await page.waitForURL("**/en/materials");
    await expect(page.getByRole("cell", { name: "MAT-E2E-01" })).toBeVisible();
  });

  test("bn materials page renders Bangla labels with Latin codes", async ({ page }) => {
    await page.goto("/bn/materials");
    await expect(page.getByRole("heading", { name: "উপকরণ", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "RM-FAB-01" })).toBeVisible();
  });
});

test.describe("materials screens — role gating", () => {
  test.describe("as merchandiser", () => {
    test.use({ storageState: MERCH_STATE });

    test("sees the list and the create affordance", async ({ page }) => {
      await page.goto("/en/materials");
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("cell", { name: "RM-FAB-01" })).toBeVisible();
      await expect(page.getByRole("link", { name: "New material" })).toBeVisible();
    });
  });

  test.describe("as approver", () => {
    test.use({ storageState: APPROVER_STATE });

    test("sees the list but no create affordance", async ({ page }) => {
      await page.goto("/en/materials");
      await expect(page.getByRole("status")).toBeHidden();
      await expect(page.getByRole("cell", { name: "RM-FAB-01" })).toBeVisible();
      await expect(page.getByRole("link", { name: "New material" })).toBeHidden();
    });
  });
});

test.describe.serial("users screens", () => {
  test.use({ storageState: STATE_FILE });

  test("nav link lists the seeded users", async ({ page }) => {
    await page.goto("/en/dashboard");
    await page.getByRole("link", { name: "Users" }).click();
    await page.waitForURL("**/en/users");
    await expect(page.getByRole("heading", { name: "Users", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "admin@tzl.demo" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "merchandiser@tzl.demo" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "approver@tzl.demo" })).toBeVisible();
  });

  test("create user via the form lands back on the list", async ({ page }) => {
    await page.goto("/en/users/new");
    await page.locator("#user-email").fill("e2e-user@tzl.demo");
    await page.locator("#user-name").fill("E2E User");
    await page.locator("#user-password").fill("E2e#12345");
    await page.getByRole("checkbox", { name: "Merchandiser" }).check();
    await page.getByRole("button", { name: "Create user" }).click();
    await page.waitForURL("**/en/users");
    await expect(page.getByRole("cell", { name: "e2e-user@tzl.demo" })).toBeVisible();
  });

  test("deactivate then reactivate a user from the list", async ({ page }) => {
    await page.goto("/en/users");
    const row = page.getByRole("row").filter({ hasText: "e2e-user@tzl.demo" });
    await row.getByRole("button", { name: "Deactivate" }).click();
    await expect(row.getByText("Inactive")).toBeVisible();
    await row.getByRole("button", { name: "Reactivate" }).click();
    await expect(row.getByText("Active").first()).toBeVisible();
  });

  test("bn users page renders Bangla labels with Latin emails", async ({ page }) => {
    await page.goto("/bn/users");
    await expect(page.getByRole("heading", { name: "ব্যবহারকারীরা", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "admin@tzl.demo" })).toBeVisible();
  });
});

test.describe("users screens — role gating", () => {
  test.describe("as merchandiser", () => {
    test.use({ storageState: MERCH_STATE });

    test("no Users nav entry and the direct URL is refused", async ({ page }) => {
      await page.goto("/en/dashboard");
      await expect(page.getByRole("link", { name: "Users" })).toBeHidden();
      await page.goto("/en/users");
      await expect(page.getByText("You do not have permission to view users.")).toBeVisible();
    });
  });
});

test.describe.serial("audit screen", () => {
  test.use({ storageState: STATE_FILE });

  test("nav link lists audit entries and filters by entity type", async ({ page }) => {
    await page.goto("/en/dashboard");
    await page.getByRole("link", { name: "Audit" }).click();
    await page.waitForURL("**/en/audit");
    await expect(page.getByRole("heading", { name: "Audit log", level: 1 })).toBeVisible();
    // The journey's writes are audited with dotted commands (ord.buyer.create, …).
    await expect(page.getByRole("cell", { name: "ord.buyer.create" }).first()).toBeVisible();

    await page.locator("#audit-entity-type").fill("ord.customer_order");
    await page.getByRole("button", { name: "Apply filter" }).click();
    await expect(page.getByRole("heading", { name: "Audit log", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "ord.order.confirm" }).first()).toBeVisible();
    await expect(page.getByRole("cell", { name: "ord.buyer.create" })).toBeHidden();
  });

  test("bn audit page renders Bangla labels with Latin commands", async ({ page }) => {
    await page.goto("/bn/audit");
    await expect(page.getByRole("heading", { name: "অডিট লগ", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "ord.buyer.create" }).first()).toBeVisible();
  });
});

test.describe("audit screen — perm-driven nav", () => {
  test.describe("as merchandiser", () => {
    test.use({ storageState: MERCH_STATE });

    // audit.read is granted to every pilot role in the seed, so the Audit nav entry shows for
    // merchandisers too (roadmap's "Admin-only" note does not match the seeded grants — kept
    // permission-driven; the admin can tighten role grants in the Users screen).
    test("sees the Audit nav entry and the trail", async ({ page }) => {
      await page.goto("/en/dashboard");
      await expect(page.getByRole("link", { name: "Audit" })).toBeVisible();
      await page.goto("/en/audit");
      await expect(page.getByRole("cell", { name: "ord.buyer.create" }).first()).toBeVisible();
    });
  });
});

test.describe.serial("facilities screens", () => {
  test.use({ storageState: STATE_FILE });

  test("nav link lists the seeded facility and opens its detail", async ({ page }) => {
    await page.goto("/en/dashboard");
    await page.getByRole("link", { name: "Facilities" }).click();
    await page.waitForURL("**/en/facilities");
    await expect(page.getByRole("heading", { name: "Facilities", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "FAC-01" })).toBeVisible();
    await page.getByRole("link", { name: "FAC-01" }).click();
    await page.waitForURL("**/en/facilities/*");
    // Definition-list scoping: the list table behind the soft nav shows the same strings.
    await expect(page.getByRole("definition").filter({ hasText: "Asia/Dhaka" })).toBeVisible();
    await expect(page.getByRole("definition").filter({ hasText: "TeamzLab Demo Facility" })).toBeVisible();
  });

  test("bn facilities pages render Bangla labels with Latin codes", async ({ page }) => {
    await page.goto("/bn/facilities");
    await expect(page.getByRole("heading", { name: "ফ্যাক্টরি", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "FAC-01" })).toBeVisible();
  });
});

test.describe.serial("sampling screens", () => {
  test.use({ storageState: MERCH_STATE });

  test("nav link lists the seeded round", async ({ page }) => {
    await page.goto("/en/dashboard");
    await expect(page.getByRole("link", { name: "Sampling" })).toBeVisible();
    await page.getByRole("link", { name: "Sampling" }).click();
    await page.waitForURL("**/en/sampling");
    await expect(page.getByRole("heading", { name: "Sampling rounds", level: 1 })).toBeVisible();
    // Demo seed: SMP-001, Fit round, Sent status (R-SMP-6).
    await expect(page.getByRole("cell", { name: "SMP-001" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "Fit", exact: true })).toBeVisible();
    // R-FE-5: the Sent badge carries the dict label (warning tint pinned by the screenshots sweep).
    await expect(page.getByText("Sent", { exact: true })).toBeVisible();
    // Merchandiser holds smp.round.create — the New affordance shows.
    await expect(page.getByRole("link", { name: "New sampling round" })).toBeVisible();
  });

  test("bn sampling page renders Bangla labels with Latin codes", async ({ page }) => {
    await page.goto("/bn/sampling");
    await expect(page.getByRole("heading", { name: "স্যাম্পলিং রাউন্ড", level: 1 })).toBeVisible();
    await expect(page.getByRole("cell", { name: "SMP-001" })).toBeVisible();
    // status.sent + roundTypes.fit — Bangla labels, Latin code cell.
    await expect(page.getByText("পাঠানো হয়েছে", { exact: true })).toBeVisible();
    await expect(page.getByText("ফিট", { exact: true })).toBeVisible();
  });

  test("create form round-trips: submit lands on detail URL and lists the round", async ({ page }) => {
    const code = `SMP-E2E-${Date.now()}`;
    await page.goto("/en/sampling/new");
    await expect(page.getByRole("heading", { name: "New sampling round", level: 1 })).toBeVisible();
    // Approved-only options from GET /pdm/styles ({style.code} · v{n}); demo seed has STY-001 · v1.
    await page.getByLabel("Round no.").fill(code);
    await page.getByLabel("Approved style version").selectOption({ label: "STY-001 · v1" });
    await page.getByLabel("Round type").selectOption("Fit");
    await page.getByLabel("Notes").fill("screens spec round");
    await page.getByRole("button", { name: "Create sampling round" }).click();
    // The detail page itself lands with Task 4 — the URL shape is the contract here.
    await page.waitForURL(/\/en\/sampling\/[0-9a-f-]{36}/);
    await page.goto("/en/sampling");
    await expect(page.getByRole("cell", { name: code })).toBeVisible();
  });

  test("create form validation: empty roundType shows a field error and stays", async ({ page }) => {
    await page.goto("/en/sampling/new");
    await page.getByLabel("Round no.").fill(`SMP-E2E-${Date.now()}`);
    await page.getByLabel("Approved style version").selectOption({ label: "STY-001 · v1" });
    await page.getByRole("button", { name: "Create sampling round" }).click();
    // noValidate form; the server is the validator — VALIDATION_FAILED lands under the input.
    await expect(page.locator("#sampling-round-type-error")).toBeVisible();
    await expect(page).toHaveURL(/\/en\/sampling\/new$/);
  });
});

// Read-less-role probe (nav hiding for a role WITHOUT smp.round.read): no seeded
// pilot role lacks smp.round.read (admin/merchandiser/approver all hold it), so
// the negative nav-gating pin needs a role edit via the Users screen — deferred
// to Task 4's role probe per plan Task 1 Step 2.
