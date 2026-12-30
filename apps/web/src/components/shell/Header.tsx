"use client";

import Link from "next/link";
import { LogoutIcon, SearchIcon, UserIcon } from "@/components/icons";
import { ThemeToggle } from "@/components/theme/ThemeToggle";
import { LangSwitch } from "@/components/shell/LangSwitch";
import { MobileNav } from "@/components/shell/MobileNav";
import { TourModal } from "@/components/tour/TourModal";
import { MAX_QUERY_LENGTH, MIN_QUERY_LENGTH } from "@/lib/search";
import type { Dict, Lang } from "@/lib/i18n/getDict";

export function Header({ lang, dict, perms }: { lang: Lang; dict: Dict; perms: string[] }) {

  async function logout() {
    await fetch("/api/auth/logout", { method: "POST" });
    // Full document navigation so the cleared cookie is re-read server-side.
    // eslint-disable-next-line @next/next/no-location-assign-relative-destination
    window.location.assign(`/${lang}/login`);
  }

  return (
    <header className="sticky top-0 z-10 flex h-[72px] shrink-0 items-center gap-4 border-b border-border bg-background px-6">
      <MobileNav lang={lang} dict={dict} perms={perms} />
      {/* Global search: a plain GET form so the query lives in the URL (back/forward, sharing). */}
      <form role="search" action={`/${lang}/search`} method="get" className="min-w-0 flex-1">
        <label htmlFor="global-search" className="sr-only">
          {dict.header.searchLabel}
        </label>
        <div className="relative max-w-[320px]">
          <span
            aria-hidden="true"
            className="pointer-events-none absolute start-3 top-1/2 -translate-y-1/2 text-sidebar-foreground"
          >
            <SearchIcon />
          </span>
          <input
            id="global-search"
            name="q"
            type="search"
            required
            minLength={MIN_QUERY_LENGTH}
            maxLength={MAX_QUERY_LENGTH}
            autoComplete="off"
            spellCheck={false}
            enterKeyHint="search"
            placeholder={dict.header.searchPlaceholder}
            className="h-10 w-full rounded-lg border border-input bg-background ps-9 pe-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          />
        </div>
      </form>
      <div className="ms-auto flex shrink-0 items-center gap-2">
        {/* Phones: these three live in the drawer (MobileNav) so the search box keeps its width. */}
        <div className="hidden items-center gap-2 sm:flex">
          <TourModal lang={lang} dict={dict} />
          <LangSwitch lang={lang} dict={dict} />
          <ThemeToggle label={dict.header.themeToggle} />
        </div>
        <Link
          href={`/${lang}/account`}
          aria-label={dict.header.avatar}
          title={dict.header.avatar}
          className="flex size-10 shrink-0 items-center justify-center rounded-full border border-border text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <UserIcon />
        </Link>
        <button
          type="button"
          aria-label={dict.header.logout}
          title={dict.header.logout}
          onClick={logout}
          className="flex size-10 shrink-0 items-center justify-center rounded-full border border-border text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <LogoutIcon />
        </button>
      </div>
    </header>
  );
}
