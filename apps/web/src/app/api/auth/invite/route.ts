import { API_URL } from "@/lib/api";

/**
 * Invite-accept proxy (spec 2026-12-08): forwards { token, displayName, password } to the
 * API's anonymous accept endpoint. Issues NO session artifacts (spec ruling — the invitee
 * logs in normally); problem+json failures are forwarded unchanged.
 */
export async function POST(request: Request) {
  const payload = await request.json().catch(() => ({}));

  let res: Response;
  try {
    res = await fetch(`${API_URL}/iam/invites/accept`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload),
      cache: "no-store",
    });
  } catch {
    return Response.json({ code: "NETWORK" }, { status: 502 });
  }

  const body = await res.text();
  return new Response(body, {
    status: res.status,
    headers: { "Content-Type": res.headers.get("content-type") ?? "application/json" },
  });
}
