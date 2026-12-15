import { NextResponse, type NextRequest } from "next/server";

// Same constant as SESSION_COOKIE in lib/api.ts — duplicated because proxy files
// must not import modules that use next/headers.
const SESSION_COOKIE = "rmg_session";

const LANG_COOKIE = "rmg_lang";
const LANGS = ["en", "bn"];

/** Tenant defaultLocale for a bare-path landing. No cache: bare-path hits are
 * rare and a cache would serve a stale locale after the admin flips the default. */
async function tenantLocale(session: string): Promise<"en" | "bn"> {
  try {
    const base = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5000/api/v1";
    const res = await fetch(`${base}/org/tenants/current`, {
      headers: { Authorization: `Bearer ${session}` },
      cache: "no-store",
      signal: AbortSignal.timeout(2000),
    });
    if (!res.ok) return "en";
    const body = (await res.json()) as { data?: { defaultLocale?: string } };
    return body.data?.defaultLocale === "bn" ? "bn" : "en";
  } catch {
    return "en";
  }
}

/**
 * Session gate: any /[lang]/... route except /[lang]/login and /[lang]/signup
 * requires the session cookie (presence only — no server-side token validation
 * in the proxy, per plan). API routes and static assets are excluded via the
 * matcher below. Bare paths (the API's dev-mode links, bare bookmarks) get a
 * locale picked for them: explicit rmg_lang cookie choice → signed-in tenant
 * default → en; the redirect only chooses the prefix and never touches the
 * query string (one-time tokens survive the hop).
 */
export async function proxy(request: NextRequest) {
  const { pathname, search } = request.nextUrl;
  const lang = pathname.split("/")[1];
  if (!LANGS.includes(lang)) {
    const cookieLang = request.cookies.get(LANG_COOKIE)?.value;
    const session = request.cookies.get(SESSION_COOKIE)?.value;
    const resolved =
      cookieLang === "bn" || cookieLang === "en"
        ? cookieLang
        : session
          ? await tenantLocale(session)
          : "en";
    const rest = pathname === "/" ? "" : pathname;
    return NextResponse.redirect(new URL(`/${resolved}${rest}${search}`, request.url));
  }
  const publicPath =
    pathname === `/${lang}/login` ||
    pathname === `/${lang}/signup` ||
    pathname === `/${lang}/verify` ||
    pathname.startsWith(`/${lang}/invite/`);
  if (!LANGS.includes(lang) || publicPath) return NextResponse.next();
  if (request.cookies.has(SESSION_COOKIE)) return NextResponse.next();
  return NextResponse.redirect(new URL(`/${lang}/login`, request.url));
}

export const config = {
  // Everything except api routes, Next internals and metadata/static files.
  matcher: "/((?!api|_next/static|_next/image|favicon.ico|sitemap.xml|robots.txt|.*\\..*).*)",
};
