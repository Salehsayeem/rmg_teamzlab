import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { BuyersSkeleton, ErrorState } from "@/components/buyers/BuyerStates";
import type { MaterialDto } from "@/components/boms/BomStates";
import { MaterialForm } from "@/components/materials/MaterialForm";
import { updateMaterial } from "@/lib/actions/materials";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// Mirrors the other [id] routes: the id read is runtime access, so the route
// renders blocking instead of prerendering a shell.
export const instant = false;

/** Streaming child: fetch + perm read sit inside the Suspense boundary (cacheComponents). */
async function MaterialEdit({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang: langName, id } = await params;
  if (!GUID.test(id)) notFound();
  const lang = langName as Lang;
  const dict = getDict(lang);
  const d = dict.materials;

  if (!(await can("pdm.material.edit"))) {
    return (
      <p role="alert" className="rounded-lg border border-border bg-card p-6 text-sm">
        {d.errors.editDenied}
      </p>
    );
  }

  // Materials have no GET-by-id endpoint — resolve from the tenant list (pilot scale).
  let material: MaterialDto | undefined;
  let failed = false;
  try {
    material = (await apiFetch<MaterialDto[]>("/pdm/materials")).data.find((m) => m.id === id);
  } catch (e) {
    // 404-family answers come back as a resolved empty list only when the id is
    // foreign; a failed fetch (network/5xx) lands here.
    if (e instanceof ApiError && e.status === 404) notFound();
    failed = true;
  }

  if (!material && !failed) notFound();
  if (failed || !material) {
    return (
      <ErrorState
        title={d.states.error}
        body={d.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/materials/${id}/edit`}
        retryLabel={d.states.retry}
      />
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/materials`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {d.back}
        </Link>
      </div>
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{d.form.editTitle}</h1>
      </header>
      <MaterialForm
        lang={lang}
        dict={dict}
        uoms={(await apiFetch<{ code: string; name: string }[]>("/pdm/uoms")).data.map((u) => ({
          code: u.code,
          name: u.name,
        }))}
        action={updateMaterial.bind(null, lang, id)}
        initial={{
          code: material.code,
          name: material.name,
          category: material.category,
          baseUomCode: material.baseUomCode,
          revision: material.revision ?? 1,
        }}
        submitLabel={d.form.update}
        cancelHref={`/${lang}/materials`}
      />
    </div>
  );
}

export default async function MaterialEditPage({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang } = await params;
  return (
    <Suspense fallback={<BuyersSkeleton label={getDict(lang as Lang).materials.states.loading} />}>
      <MaterialEdit params={params} />
    </Suspense>
  );
}
