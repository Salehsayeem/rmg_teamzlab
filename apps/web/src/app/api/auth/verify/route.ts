import { API_URL } from "@/lib/api";

/**
 * Email-verification proxy (spec 2026-12-08): forwards { token } to the API's anonymous
 * verify endpoint. No session artifacts; problem+json failures forwarded unchanged.
 */
export async function POST(request: Request) {
  const payload = await request.json().catch(() => ({}));

  let res: Response;
  try {
    res = await fetch(`${API_URL}/iam/verify`, {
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
