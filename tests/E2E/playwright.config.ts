import { execSync } from "node:child_process";
import { defineConfig } from "@playwright/test";

/**
 * Plan-mandated agent verification ports: web 3101 / API 5101. E2E_WEB_URL /
 * E2E_API_URL override them (e.g. a parallel agent's servers squatting the
 * defaults on the shared machine) — the global setup boots both servers on
 * these very URLs, so the override applies end to end.
 * Owner rule (2026-12-15): a busy port floats to the next free one — orphans
 * survive hard kills on this machine, so the walk happens BEFORE anything
 * reads these exports (baseURL, global-setup, harness all import them).
 */
function portBusy(port: number): boolean {
  try {
    execSync(`netstat -ano | findstr LISTENING | findstr /C:":${port} "`, { stdio: "ignore" });
    return true;
  } catch {
    return false;
  }
}

function firstFree(start: number): number {
  let port = start;
  while (portBusy(port) && port < start + 20) port += 1;
  return port;
}

// Workers re-evaluate this module, so the pick happens ONCE: the first loader
// probes and pins the result into process.env, which child workers inherit.
if (process.env.E2E_WEB_URL === undefined) {
  const webPort = firstFree(3101);
  const apiPort = firstFree(5101);
  process.env.E2E_WEB_URL = `http://localhost:${webPort}`;
  process.env.E2E_API_URL = `http://localhost:${apiPort}`;
  if (webPort !== 3101 || apiPort !== 5101)
    console.log(`[e2e] port float: web :${webPort}, api :${apiPort}`);
}

export const WEB_URL = process.env.E2E_WEB_URL;
export const API_URL = process.env.E2E_API_URL;

export default defineConfig({
  testDir: ".",
  // Serial: the journey builds state step by step (buyer → style → BOM → order)
  // and the login rate limiter allows 10 attempts/min/IP.
  workers: 1,
  retries: 0,
  timeout: 60_000,
  reporter: [["list"]],
  globalSetup: "./global-setup",
  globalTeardown: "./global-teardown",
  use: {
    baseURL: WEB_URL,
    screenshot: "only-on-failure",
    trace: "retain-on-failure",
  },
  projects: [{ name: "chromium", use: { browserName: "chromium" } }],
});
