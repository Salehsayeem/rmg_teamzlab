import { Suspense } from "react";
import Link from "next/link";
import { AlertIcon, ChevronRightIcon, InboxIcon } from "@/components/icons";
import { BuyersSkeleton, EmptyState, ErrorState } from "@/components/buyers/BuyerStates";
import { apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Dict, type Lang } from "@/lib/i18n/getDict";

type AuditRow = {
  id: string;
  actorDisplay: string;
  command: string;
  entityType: string;
  entityId: string;
  reason: string | null;
  occurredAtUtc: string;
};

type SearchParams = { entityType?: string; entityId?: string; pageSize?: string; cursor?: string };

const CONTROL =
  "h-10 rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

/** URL for an audit page: filters + pageSize + optional keyset cursor. */
function auditHref(lang: Lang, sp: SearchParams, cursor?: string): string {
  const q = new URLSearchParams({ pageSize: sp.pageSize ?? "20" });
  if (sp.entityType) q.set("entityType", sp.entityType);
  if (sp.entityId) q.set("entityId", sp.entityId);
  if (cursor) q.set("cursor", cursor);
  return `/${lang}/audit?${q}`;
}

/** Streaming child: every runtime read (cookies, searchParams, fetch) sits inside the Suspense boundary. */
async function AuditList({ sp, lang, dict }: { sp: Promise<SearchParams>; lang: Lang; dict: Dict }) {
  const search = await sp;
  const pageSize = Math.min(Math.max(Number(search.pageSize) || 20, 1), 100);
  const d = dict.audit;

  if (!(await can("audit.read"))) {
    return (
      <div className="rounded-lg border border-border bg-card p-6 text-sm text-sidebar-foreground">
        {dict.users.perm.viewHint}
      </div>
    );
  }

  let rows: AuditRow[] = [];
  let nextCursor: string | undefined;
  let failed = false;
  try {
    const q = new URLSearchParams({ pageSize: String(pageSize) });
    if (search.entityType) q.set("entityType", search.entityType);
    if (search.entityId) q.set("entityId", search.entityId);
    const { data, meta } = await apiFetch<AuditRow[]>(`/audit/events?${q}`);
    rows = data;
    const pageMeta = meta as { nextCursor?: unknown };
    nextCursor = typeof pageMeta.nextCursor === "string" ? pageMeta.nextCursor : undefined;
  } catch {
    failed = true;
  }

  if (failed) {
    return (
      <ErrorState
        title={d.states.error}
        body={d.states.errorBody}
        icon={<AlertIcon />}
        retryHref={auditHref(lang, search)}
        retryLabel={d.states.retry}
      />
    );
  }

  if (rows.length === 0 && !search.cursor) {
    return (
      <div className="rounded-lg border border-border bg-card p-6">
        <EmptyState title={d.empty} body={d.emptyBody} icon={<InboxIcon />} />
      </div>
    );
  }

  return <AuditTable lang={lang} dict={dict} rows={rows} search={search} nextCursor={nextCursor} />;
}

function AuditTable({
  lang,
  dict,
  rows,
  search,
  nextCursor,
}: {
  lang: Lang;
  dict: Dict;
  rows: AuditRow[];
  search: SearchParams;
  nextCursor?: string;
}) {
  const d = dict.audit;
  return (
    <section aria-labelledby="audit-table-title" className="rounded-lg border border-border bg-card p-6">
      <h2 id="audit-table-title" className="text-base font-semibold">
        {d.title}
      </h2>
      <form method="get" action={`/${lang}/audit`} className="mt-4 flex flex-wrap items-end gap-2">
        <div>
          <label htmlFor="audit-entity-type" className="block text-xs font-medium text-sidebar-foreground">
            {d.filter.entityType}
          </label>
          <input
            id="audit-entity-type"
            name="entityType"
            type="text"
            autoComplete="off"
            defaultValue={search.entityType ?? ""}
            className={`mt-1 ${CONTROL}`}
          />
        </div>
        <div>
          <label htmlFor="audit-entity-id" className="block text-xs font-medium text-sidebar-foreground">
            {d.filter.entityId}
          </label>
          <input
            id="audit-entity-id"
            name="entityId"
            type="text"
            autoComplete="off"
            defaultValue={search.entityId ?? ""}
            className={`mt-1 ${CONTROL}`}
          />
        </div>
        <button
          type="submit"
          className="h-10 rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          {d.filter.apply}
        </button>
      </form>
      <div className="mt-4 overflow-x-auto">
        <table className="w-full min-w-[680px] border-collapse text-sm">
          <thead>
            <tr className="border-b border-border">
              <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.when}</th>
              <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.actor}</th>
              <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.command}</th>
              <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.entityType}</th>
              <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.reason}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.id} className="border-b border-border last:border-b-0">
                <td className="whitespace-nowrap px-2 py-2.5 text-sidebar-foreground">
                  {row.occurredAtUtc.slice(0, 16).replace("T", " ")}
                </td>
                <td className="px-2 py-2.5 font-mono text-xs text-sidebar-foreground">{row.actorDisplay}</td>
                <td className="px-2 py-2.5 font-medium">{row.command}</td>
                <td className="px-2 py-2.5 text-sidebar-foreground">{row.entityType}</td>
                <td dir="auto" className="px-2 py-2.5 text-sidebar-foreground">{row.reason ?? "—"}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div className="mt-4 flex justify-end">
        {nextCursor ? (
          <Link
            href={auditHref(lang, search, nextCursor)}
            className="flex h-10 items-center gap-1.5 rounded-lg border border-border px-3 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {d.pagination.next}
            <ChevronRightIcon />
          </Link>
        ) : (
          <span
            aria-disabled="true"
            className="flex h-10 items-center gap-1.5 rounded-lg border border-border px-3 text-sm font-medium text-sidebar-foreground opacity-50"
          >
            {d.pagination.next}
            <ChevronRightIcon />
          </span>
        )}
      </div>
    </section>
  );
}

export default async function AuditPage({ params, searchParams }: {
  params: Promise<{ lang: Lang }>;
  searchParams: Promise<SearchParams>;
}) {
  const { lang } = await params;
  const dict = getDict(lang);
  const d = dict.audit;

  return (
    <div className="flex flex-col gap-6">
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{d.title}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{d.subtitle}</p>
      </header>
      <Suspense fallback={<BuyersSkeleton label={d.states.loading} />}>
        <AuditList sp={searchParams} lang={lang} dict={dict} />
      </Suspense>
    </div>
  );
}
