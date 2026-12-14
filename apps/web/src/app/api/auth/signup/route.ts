import { cookies } from "next/headers";
import { API_URL, SESSION_COOKIE } from "@/lib/api";

/**
 * Signup proxy (onboarding): forwards { tenantName, email, password } to the API's
 * tenant signup endpoint and upgrades the returned access token into the httpOnly
 * `rmg_session` cookie, exactly like the login proxy. Problem+json failures are
 * forwarded unchanged — VALIDATION_FAILED carries field-keyed `errors` that the
 * SignupForm maps under inputs, so no normalization here.
 */
export async function POST(request: Request) {
  const payload = await request.json().catch(() => ({}));

  let res: Response;
  try {
    res = await fetch(`${API_URL}/org/tenants/signup`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload),
      cache: "no-store",
    });
  } catch {
    return Response.json({ code: "NETWORK", errors: [] }, { status: 502 });
  }

  if (!res.ok) {
    const problem = (await res.json().catch(() => null)) as Record<string, unknown> | null;
    return Response.json(problem ?? { code: "UNKNOWN" }, { status: res.status });
  }

  const envelope = (await res.json().catch(() => null)) as {
    data?: { accessToken?: string; expiresInSeconds?: number; verifyUrl?: string };
  } | null;
  const { accessToken, expiresInSeconds } = envelope?.data ?? {};
  if (!accessToken) {
    return Response.json({ code: "UNKNOWN" }, { status: 502 });
  }

  const store = await cookies();
  store.set({
    name: SESSION_COOKIE,
    value: accessToken,
    httpOnly: true,
    sameSite: "lax",
    path: "/",
    maxAge: expiresInSeconds ?? 8 * 60 * 60,
    secure: process.env.NODE_ENV === "production",
  });
  // verifyUrl rides the signup envelope (spec): the fresh admin's one-time verification link.
  return Response.json({ ok: true, verifyUrl: envelope?.data?.verifyUrl ?? null });
}
