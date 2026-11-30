import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { CreateRoundPanel, type VersionOption } from "@/components/sampling/CreateRoundPanel";
import { SamplingSkeleton, ErrorState } from "@/components/sampling/SamplingStates";
import { apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, isLang, type Dict, type Lang } from "@/lib/i18n/getDict";

/** pdm read shape — only the fields the capture form consumes (structural). */
type StyleRow = {
  id: string;
  code: string;
  versions: { id: string; version: number; status: string }[];
};

/** Streaming child: the runtime reads (cookies via apiFetch) sit inside the Suspense boundary. */
async function NewSamplingForm({ lang, dict }: { lang: Lang; dict: Dict }) {
  const t = dict.sampling;
  const canCreate = await can("smp.round.create");

  let styles: StyleRow[] = [];
  try {
    // Reference data read (pdm.style.read). R-FE-7: a perm gap or outage degrades
    // (the form still renders); it never blocks on this reference read.
    styles = (await apiFetch<StyleRow[]>("/pdm/styles")).data;
  } catch {
    // Degraded path: empty option list; the server re-validates styleVersionId.
  }

  if (!canCreate) {
    return (
      <ErrorState
        title={t.states.error}
        body={t.errors.generic}
        icon={<AlertIcon />}
        retryHref={`/${lang}/sampling`}
        retryLabel={t.states.retry}
      />
    );
  }

  // Approved versions only: the capture form's options (`{style.code} · v{n}`).
  const versions: VersionOption[] = styles
    .flatMap((style) =>
      style.versions
        .filter((version) => version.status === "Approved")
        .map((version) => ({
          id: version.id,
          label: style.code ? `${style.code} · v${version.version}` : version.id,
        })),
    )
    .sort((a, b) => a.label.localeCompare(b.label));

  return <CreateRoundPanel lang={lang} dict={dict} versions={versions} />;
}

export default async function NewSamplingPage({ params }: { params: Promise<{ lang: string }> }) {
  const { lang } = await params;
  if (!isLang(lang)) notFound();
  const dict = getDict(lang);
  const t = dict.sampling;

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/sampling`}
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
      <Suspense fallback={<SamplingSkeleton label={t.states.loading} />}>
        <NewSamplingForm lang={lang} dict={dict} />
      </Suspense>
    </div>
  );
}
