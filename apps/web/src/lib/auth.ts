import { cookies } from "next/headers";
import { SESSION_COOKIE } from "./api";

/**
 * Reads the httpOnly `rmg_session` cookie value (set later by the login proxy
 * route, Task 17). Null when signed out.
 */
export async function getSessionToken(): Promise<string | null> {
  return (await cookies()).get(SESSION_COOKIE)?.value ?? null;
}

/**
 * Decodes the JWT payload's repeated `perm` claim from the session cookie.
 * No signature verification — the API enforces authorization; the web only
 * gates UI affordances (button disabled states, page-level notices).
 */
export async function getPerms(): Promise<string[]> {
  const segment = (await getSessionToken())?.split(".")[1];
  if (!segment) return [];
  try {
    const payload = JSON.parse(Buffer.from(segment, "base64url").toString()) as {
      perm?: unknown;
    };
    if (typeof payload.perm === "string") return [payload.perm];
    return Array.isArray(payload.perm)
      ? payload.perm.filter((p): p is string => typeof p === "string")
      : [];
  } catch {
    return [];
  }
}

/** Identity claims from the session JWT (unverified decode; the API is the authority). */
export type SessionIdentity = {
  sub: string;
  name: string;
  email: string;
  roles: string[];
  tenant: string;
};

/** Decodes sub/name/email/roles/tenant from the session cookie. Null when signed out. */
export async function getSessionIdentity(): Promise<SessionIdentity | null> {
  const segment = (await getSessionToken())?.split(".")[1];
  if (!segment) return null;
  try {
    const payload = JSON.parse(Buffer.from(segment, "base64url").toString()) as {
      sub?: unknown;
      name?: unknown;
      email?: unknown;
      roles?: unknown;
      tenant?: unknown;
    };
    if (typeof payload.sub !== "string" || typeof payload.name !== "string") return null;
    return {
      sub: payload.sub,
      name: payload.name,
      email: typeof payload.email === "string" ? payload.email : "",
      roles: Array.isArray(payload.roles)
        ? payload.roles.filter((r): r is string => typeof r === "string")
        : [],
      tenant: typeof payload.tenant === "string" ? payload.tenant : "",
    };
  } catch {
    return null;
  }
}
