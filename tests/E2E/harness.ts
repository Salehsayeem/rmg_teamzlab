import { readFileSync } from "node:fs";
import path from "node:path";
import type { Browser, BrowserContext, Cookie, Locator, Page } from "@playwright/test";
import { API_URL } from "./playwright.config";

/** Shared harness helpers: the API base and the session token taken from the
 * storage state the flow spec's UI login saved (no extra login calls — the
 * login rate limiter allows 10/min/IP). */
export const API_V1 = `${API_URL}/api/v1`;
export const STATE_FILE = path.join(__dirname, ".run", "state.json");

/** Save the signed-in storage state with the wizard pre-dismissed (R-TW-3):
 * the tour auto-opens for any context whose localStorage lacks rmg-tour-done
 * (the app's TOUR_STORAGE_KEY — presence is what matters, any value works),
 * and its backdrop would overlay every other spec's pages. Every login that
 * writes STATE_FILE presets the flag, so flow/nav-focus/screenshots start
 * tour-free; tour.spec clears it again where it needs a genuine first run. */
export async function saveStateTourDismissed(page: Page, statePath: string = STATE_FILE): Promise<void> {
  await page.evaluate(() => localStorage.setItem("rmg-tour-done", "1"));
  await page.context().storageState({ path: statePath });
}

export function sessionToken(): string {
  const state = JSON.parse(readFileSync(STATE_FILE, "utf8")) as {
    origins: { localStorage: { name: string; value: string }[] }[];
    cookies: { name: string; value: string }[];
  };
  // The web's session cookie holds the raw JWT (rmg_session, httpOnly).
  return state.cookies.find((c) => c.name === "rmg_session")?.value ?? "";
}

/**
 * The admin session's JWT with one signature character flipped. The claims still decode,
 * so the web gates its UI exactly as for the admin — but the API rejects the token, so
 * every server-side read it authorizes fails for real. page.route() only sees the
 * browser's traffic; this is how an RSC fetch failure is staged.
 */
export function adminTokenSignatureBroken(): string {
  const [header, payload, signature] = sessionToken().split(".");
  const last = signature.slice(-1);
  return `${header}.${payload}.${signature.slice(0, -1)}${last === "A" ? "B" : "A"}`;
}

/**
 * The admin session's JWT with its claims rewritten by `mutate`. The signature no longer
 * verifies, so the API would reject it — only UI-gated branches that make no API call can
 * be driven this way (perm hints, nav filtering).
 */
export function adminTokenClaims(mutate: (claims: Record<string, unknown>) => void): string {
  const [header, payload, signature] = sessionToken().split(".");
  const claims = JSON.parse(Buffer.from(payload, "base64url").toString()) as Record<string, unknown>;
  mutate(claims);
  return `${header}.${Buffer.from(JSON.stringify(claims)).toString("base64url")}.${signature}`;
}

/** A signed-in context whose session cookie carries `token` instead of the admin's. */
export async function contextWithToken(browser: Browser, token: string): Promise<BrowserContext> {
  const context = await browser.newContext({ storageState: STATE_FILE });
  const state = JSON.parse(readFileSync(STATE_FILE, "utf8")) as { cookies: Cookie[] };
  const session = state.cookies.find((c) => c.name === "rmg_session");
  if (!session) throw new Error("STATE_FILE carries no rmg_session cookie");
  await context.addCookies([{ ...session, value: token }]);
  return context;
}

/** The page's own alert(s). Next's route announcer carries role="alert" as well — an
 *  empty, visually hidden node — so a bare getByRole("alert") matches it: once as an
 *  empty string, twice as a strict-mode violation. */
export function pageAlerts(page: Page): Locator {
  return page.locator('[role="alert"]:not(#__next-route-announcer__)');
}

/** A genuinely signed-out context. Playwright fills every UNSET option of
 *  browser.newContext() from the spec's combined `use` options — inside a file that sets
 *  `test.use({ storageState })` a bare newContext() is signed in as that user. */
export async function signedOutContext(browser: Browser): Promise<BrowserContext> {
  return browser.newContext({ storageState: { cookies: [], origins: [] } });
}

export async function apiGet(path: string): Promise<Response> {
  return fetch(`${API_V1}${path}`, { headers: { Authorization: `Bearer ${sessionToken()}` } });
}

export async function apiPost(path: string, body?: unknown, idempotencyKey?: string): Promise<Response> {
  return fetch(`${API_V1}${path}`, {
    method: "POST",
    headers: {
      Authorization: `Bearer ${sessionToken()}`,
      "Content-Type": "application/json",
      ...(idempotencyKey ? { "Idempotency-Key": idempotencyKey } : {}),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
}

export async function apiPut(path: string, body: unknown): Promise<Response> {
  return fetch(`${API_V1}${path}`, {
    method: "PUT",
    headers: { Authorization: `Bearer ${sessionToken()}`, "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });
}

/** Envelope unwrap (R-1: { data, meta }). */
export async function envelope<T>(res: Response): Promise<T> {
  expectOk(res);
  return ((await res.json()) as { data: T }).data;
}

export async function expectOk(res: Response): Promise<void> {
  if (!res.ok) throw new Error(`${res.url} → ${res.status}: ${await res.text()}`);
}

/** Select an option in the app's searchable combobox: click to open, click the option. */
export async function pickCombobox(input: Locator, label: string): Promise<void> {
  await input.click();
  await input.page().getByRole("option", { name: label, exact: true }).click();
}
