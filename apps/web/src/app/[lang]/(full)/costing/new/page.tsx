import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { CostingForm, type MaterialOption, type UomOption, type VersionOption } from "@/components/costing/CostingForm";
import { CostingSkeleton, ErrorState } from "@/components/costing/CostingStates";
import { apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, isLang, type Dict, type Lang } from "@/lib/i18n/getDict";

/** pdm read shapes — only the fields the capture form consumes (structural). */
type StyleRow = {
  id: string;
  code: string;
  versions: { id: string; version: number; status: string }[];
};
type MaterialRow = { id: string; code: string; name: string };
type UomRow = { code: string; name: string };

/** Streaming child: the runtime reads (cookies via apiFetch) sit inside the Suspense boundary. */
async function NewCostingForm({ lang, dict }: { lang: Lang; dict: Dict }) {
  const t = dict.costing;
  const canCreate = await can("cst.costing.create");

  // Without the create grant the page is a notice, never a doomed form — and no Retry:
  // reloading cannot grant a permission (the styles/new page's shape).
  if (!canCreate) {
    return (
      <div role="alert" className="flex max-w-2xl gap-3 rounded-lg bg-lighterror p-4">
        <span aria-hidden="true" className="mt-0.5 text-error">
          <AlertIcon />
        </span>
        <p className="text-sm">{t.errors.permissionDenied}</p>
      </div>
    );
  }

  let styles: StyleRow[] = [];
  let materials: MaterialRow[] = [];
  let uoms: UomRow[] = [];
  let failed = false;
  try {
    // Reference data: styles (pdm.style.read), materials + UoMs for Material lines.
    // A perm gap surfaces as the error state.
    const [stylesRes, materialsRes, uomsRes] = await Promise.all([
      apiFetch<StyleRow[]>("/pdm/styles"),
      apiFetch<MaterialRow[]>("/pdm/materials"),
      apiFetch<UomRow[]>("/pdm/uoms"),
    ]);
    styles = stylesRes.data;
    materials = materialsRes.data;
    uoms = uomsRes.data;
  } catch {
    failed = true;
  }

  if (failed) {
    return (
      <ErrorState
        title={t.states.error}
        body={t.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/costing`}
        retryLabel={t.states.retry}
      />
    );
  }

  // Approved versions only: the capture form's options (`{style.code} · v{n}`).
  const versions: VersionOption[] = styles
    .flatMap((style) =>
      style.versions
        .filter((version) => version.status === "Approved")
        .map((version) => ({ id: version.id, label: `${style.code} · v${version.version}` })),
    )
    .sort((a, b) => a.label.localeCompare(b.label));
  const materialOptions: MaterialOption[] = materials.map((material) => ({
    id: material.id,
    label: `${material.name} (${material.code})`,
  }));
  const uomOptions: UomOption[] = uoms.map((uom) => ({ code: uom.code, label: `${uom.name} (${uom.code})` }));

  return <CostingForm lang={lang} dict={dict} versions={versions} materials={materialOptions} uoms={uomOptions} />;
}

export default async function NewCostingPage({ params }: { params: Promise<{ lang: string }> }) {
  const { lang } = await params;
  if (!isLang(lang)) notFound();
  const dict = getDict(lang);
  const t = dict.costing;

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/costing`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {t.detail.back}
        </Link>
      </div>
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{t.form.title}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{t.form.subtitle}</p>
      </header>
      <Suspense fallback={<CostingSkeleton label={t.states.loading} />}>
        <NewCostingForm lang={lang} dict={dict} />
      </Suspense>
    </div>
  );
}
