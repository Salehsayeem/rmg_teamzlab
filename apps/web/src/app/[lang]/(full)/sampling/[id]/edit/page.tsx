import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { ErrorState, SamplingSkeleton } from "@/components/sampling/SamplingStates";
import { CreateRoundPanel, type VersionOption } from "@/components/sampling/CreateRoundPanel";
import { updateSamplingRound } from "@/lib/actions/sampling";
import type { SamplingRoundDto } from "@/lib/sampling";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// Mirrors the detail page: the id read is runtime access, so the route renders blocking.
export const instant = false;

/** Streaming child: fetch + perm reads sit inside the Suspense boundary (cacheComponents). */
async function SamplingEdit({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang: langName, id } = await params;
  if (!GUID.test(id)) notFound();
  const lang = langName as Lang;
  const dict = getDict(lang);
  const t = dict.sampling;

  if (!(await can("smp.round.edit"))) {
    return (
      <p role="alert" className="rounded-lg border border-border bg-card p-6 text-sm">
        {t.errors.generic}
      </p>
    );
  }

  let round: SamplingRoundDto | undefined;
  let versions: VersionOption[] = [];
  let failed = false;
  try {
    round = (await apiFetch<SamplingRoundDto>(`/smp/sampling-rounds/${id}`)).data;
    const styles = (await apiFetch<{ code: string; versions: { id: string; version: number; status: string }[] }[]>("/pdm/styles")).data;
    versions = styles
      .flatMap((style) =>
        style.versions
          .filter((version) => version.status === "Approved")
          .map((version) => ({ id: version.id, label: `${style.code} · v${version.version}` })),
      )
      .sort((a, b) => a.label.localeCompare(b.label));
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) notFound();
    failed = true;
  }

  if (failed || !round) {
    return (
      <ErrorState
        title={t.states.error}
        body={t.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/sampling/${id}/edit`}
        retryLabel={t.states.retry}
      />
    );
  }

  if (round.status !== "Draft") {
    return (
      <p role="alert" className="rounded-lg border border-border bg-card p-6 text-sm">
        {t.errors.invalidState}
      </p>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/sampling/${id}`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {t.detail.back}
        </Link>
      </div>
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{t.form.editTitle}</h1>
      </header>
      <CreateRoundPanel
        lang={lang}
        dict={dict}
        versions={versions}
        action={updateSamplingRound.bind(null, lang, id)}
        initial={{ styleVersionId: round.styleVersionId, roundType: round.roundType, notes: round.notes ?? "", revision: round.revision }}
        submitLabel={t.form.update}
        cancelHref={`/${lang}/sampling/${id}`}
      />
    </div>
  );
}

export default async function SamplingEditPage({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang } = await params;
  return (
    <Suspense fallback={<SamplingSkeleton label={getDict(lang as Lang).sampling.states.loading} />}>
      <SamplingEdit params={params} />
    </Suspense>
  );
}
