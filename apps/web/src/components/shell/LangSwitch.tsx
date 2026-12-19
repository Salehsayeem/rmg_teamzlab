"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import type { Dict, Lang } from "@/lib/i18n/getDict";

/** The one language toggle (header + public auth pages): swaps the /[lang]
 * prefix, persists the choice via the rmg_lang cookie the proxy negotiates
 * bare paths from. Full page navigation so the cookie is re-read server-side. */
export function LangSwitch({ lang, dict, className = "" }: { lang: Lang; dict: Dict; className?: string }) {
  const pathname = usePathname();
  const other: Lang = lang === "en" ? "bn" : "en";
  const langHref = `/${other}${pathname.slice(lang.length + 1)}`;

  return (
    <Link
      href={langHref}
      hrefLang={other}
      onClick={() => {
        // Persist the choice — the proxy lands bare paths on the cookie's locale.
        document.cookie = `rmg_lang=${other}; path=/; max-age=31536000; samesite=lax`;
      }}
      aria-label={`${dict.header.langSwitchTo} — ${dict.header.langToggle}`} // visible text must be part of the name (axe label-content-name-mismatch)
      title={dict.header.langToggle}
      className={`flex h-10 items-center rounded-lg border border-border px-3 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring ${className}`}
    >
      {dict.header.langSwitchTo}
    </Link>
  );
}
