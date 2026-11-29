import { Suspense } from "react";
import Link from "next/link";
import { AlertIcon, InboxIcon } from "@/components/icons";
import { BuyersSkeleton, EmptyState, ErrorState } from "@/components/buyers/BuyerStates";
import { apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Dict, type Lang } from "@/lib/i18n/getDict";

type FacilityRow = {
  id: string;
  code: string;
  name: string;
  timezone: string;
  address: string | null;
};

/** Streaming child: every runtime read (cookies, fetch) sits inside the Suspense boundary. */
async function FacilitiesList({ lang, dict }: { lang: Lang; dict: Dict }) {
  const d = dict.facilities;
  if (!(await can("org.read"))) {
    return (
      <div className="rounded-lg border border-border bg-card p-6 text-sm text-sidebar-foreground">
        {d.states.errorBody}
      </div>
    );
  }

  let rows: FacilityRow[] = [];
  let failed = false;
  try {
    rows = (await apiFetch<FacilityRow[]>("/org/facilities")).data;
  } catch {
    failed = true;
  }

  if (failed) {
    return (
      <ErrorState
        title={d.states.error}
        body={d.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/facilities`}
        retryLabel={d.states.retry}
      />
    );
  }

  if (rows.length === 0) {
    return (
      <div className="rounded-lg border border-border bg-card p-6">
        <EmptyState title={d.states.empty} body={d.states.emptyBody} icon={<InboxIcon />} />
      </div>
    );
  }

  return (
    <section aria-labelledby="facilities-table-title" className="rounded-lg border border-border bg-card p-6">
      <h2 id="facilities-table-title" className="text-base font-semibold">
        {d.title}
      </h2>
      <div className="mt-4 overflow-x-auto">
        <table className="w-full min-w-[480px] border-collapse text-sm">
          <thead>
            <tr className="border-b border-border">
              <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.code}</th>
              <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.name}</th>
              <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.timezone}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.id} className="border-b border-border last:border-b-0">
                <td className="px-2 py-2.5 font-medium">
                  <Link href={`/${lang}/facilities/${row.id}`} className="hover:underline">
                    {row.code}
                  </Link>
                </td>
                <td dir="auto" className="px-2 py-2.5 text-sidebar-foreground">{row.name}</td>
                <td className="px-2 py-2.5 text-sidebar-foreground">{row.timezone}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}

export default async function FacilitiesPage({ params }: { params: Promise<{ lang: Lang }> }) {
  const { lang } = await params;
  const dict = getDict(lang);
  const d = dict.facilities;

  return (
    <div className="flex flex-col gap-6">
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{d.title}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{d.subtitle}</p>
      </header>
      <Suspense fallback={<BuyersSkeleton label={d.states.loading} />}>
        <FacilitiesList lang={lang} dict={dict} />
      </Suspense>
    </div>
  );
}
