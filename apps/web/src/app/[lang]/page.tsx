import { redirect } from "next/navigation";
import type { Lang } from "@/lib/i18n/getDict";

/**
 * "/en" has no screen of its own — the pilot's landing page is the dashboard.
 * The [lang] layout has already rejected non-locale segments; the session gate
 * lives in the proxy, so signed-out visitors never render this (they land on
 * /{lang}/login). "/" chains here via app/(root)/page.tsx.
 */
export default async function LangIndexPage({ params }: { params: Promise<{ lang: Lang }> }) {
  const { lang } = await params;
  redirect(`/${lang}/dashboard`);
}
