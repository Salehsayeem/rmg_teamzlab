import { Suspense } from "react";
import { notFound } from "next/navigation";
import { Header } from "@/components/shell/Header";
import { Sidebar } from "@/components/shell/Sidebar";
import { getPerms, getSessionIdentity } from "@/lib/auth";
import { getDict, isLang, type Dict, type Lang } from "@/lib/i18n/getDict";

/**
 * FullLayout shell: pinned 268px sidebar + sticky 72px header + footer credit.
 * Dictionary strings are loaded server-side here and handed to the client shell.
 *
 * Perm-gated nav needs the session cookie — a runtime read — so each nav island
 * streams inside its own Suspense boundary while the static shell renders. The
 * islands pass SERIALIZABLE props only (perms / roles: string[]); nav filtering runs
 * inside the client components (icon components cannot cross the RSC boundary).
 */
async function SidebarIsland({ lang, dict }: { lang: Lang; dict: Dict }) {
  const [perms, session] = await Promise.all([getPerms(), getSessionIdentity()]);
  return <Sidebar lang={lang} dict={dict} perms={perms} roles={session?.roles ?? []} />;
}

async function HeaderIsland({ lang, dict }: { lang: Lang; dict: Dict }) {
  const [perms, session] = await Promise.all([getPerms(), getSessionIdentity()]);
  return <Header lang={lang} dict={dict} perms={perms} roles={session?.roles ?? []} />;
}

export default async function FullLayout({
  children,
  params,
}: {
  children: React.ReactNode;
  params: Promise<{ lang: string }>;
}) {
  const { lang } = await params;
  if (!isLang(lang)) notFound();
  const dict = getDict(lang);

  return (
    <div className="flex min-h-screen">
      <Suspense
        fallback={
          <aside aria-hidden="true" className="sticky top-0 hidden h-screen w-[268px] shrink-0 border-e border-sidebar-border bg-sidebar xl:block" />
        }
      >
        <SidebarIsland lang={lang} dict={dict} />
      </Suspense>
      <div className="flex min-w-0 flex-1 flex-col">
        <Suspense fallback={<div className="h-[72px] shrink-0 border-b border-border bg-background" />}>
          <HeaderIsland lang={lang} dict={dict} />
        </Suspense>
        <main className="flex-1 p-6">{children}</main>
        <footer className="border-t border-border px-6 py-4 text-xs text-sidebar-foreground">
          {dict.footer.credit}
        </footer>
      </div>
    </div>
  );
}
