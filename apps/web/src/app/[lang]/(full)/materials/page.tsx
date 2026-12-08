import { Suspense } from "react";
import Link from "next/link";
import { AlertIcon, InboxIcon, PlusIcon } from "@/components/icons";
import { BuyersSkeleton, EmptyState, ErrorState } from "@/components/buyers/BuyerStates";
import type { MaterialDto } from "@/components/boms/BomStates";
import { apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Dict, type Lang } from "@/lib/i18n/getDict";

/** Streaming child: every runtime read (cookies, fetch) sits inside the Suspense boundary. */
async function MaterialsList({ lang, dict }: { lang: Lang; dict: Dict }) {
  const d = dict.materials;
  const canCreate = await can("pdm.material.create");
  const canEdit = await can("pdm.material.edit");

  let rows: MaterialDto[] = [];
  let failed = false;
  try {
    rows = (await apiFetch<MaterialDto[]>("/pdm/materials")).data;
  } catch {
    // Only real fetch failures land here (cookies via can() ran before the try).
    failed = true;
  }

  if (failed) {
    return (
      <ErrorState
        title={d.states.error}
        body={d.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/materials`}
        retryLabel={d.states.retry}
      />
    );
  }

  const newMaterialButton = canCreate && (
    <Link
      href={`/${lang}/materials/new`}
      className="flex h-10 items-center gap-2 rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
    >
      <PlusIcon />
      {d.newMaterial}
    </Link>
  );

  if (rows.length === 0) {
    return (
      <div className="flex flex-col gap-4">
        {newMaterialButton && <div className="flex justify-end">{newMaterialButton}</div>}
        <div className="rounded-lg border border-border bg-card p-6">
          <EmptyState title={d.states.empty} body={d.states.emptyBody} icon={<InboxIcon />} />
        </div>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-4">
      {newMaterialButton && <div className="flex justify-end">{newMaterialButton}</div>}
      <section aria-labelledby="materials-table-title" className="rounded-lg border border-border bg-card p-6">
        <h2 id="materials-table-title" className="text-base font-semibold">
          {d.title}
        </h2>
        <div className="mt-4 overflow-x-auto">
          <table className="w-full min-w-[520px] border-collapse text-sm">
            <thead>
              <tr className="border-b border-border text-start">
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.code}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.name}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.category}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.uom}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.edit}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.id} className="border-b border-border last:border-b-0">
                  <td className="px-2 py-2.5 font-medium">{row.code}</td>
                  <td dir="auto" className="px-2 py-2.5 text-sidebar-foreground">{row.name}</td>
                  <td dir="auto" className="px-2 py-2.5 text-sidebar-foreground">{row.category ?? "—"}</td>
                  <td className="px-2 py-2.5 text-sidebar-foreground">{row.baseUomCode}</td>
                  <td className="px-2 py-2.5">
                    {canEdit && (
                      <Link
                        href={`/${lang}/materials/${row.id}/edit`}
                        className="font-medium text-foreground underline hover:no-underline"
                      >
                        {d.table.edit}
                      </Link>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </div>
  );
}

export default async function MaterialsPage({ params }: { params: Promise<{ lang: Lang }> }) {
  const { lang } = await params;
  const dict = getDict(lang);
  const d = dict.materials;

  return (
    <div className="flex flex-col gap-6">
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{d.title}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{d.subtitle}</p>
      </header>
      <Suspense fallback={<BuyersSkeleton label={d.states.loading} />}>
        <MaterialsList lang={lang} dict={dict} />
      </Suspense>
    </div>
  );
}
