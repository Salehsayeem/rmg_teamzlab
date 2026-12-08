import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { SamplingActions } from "@/components/sampling/SamplingActions";
import {
  SamplingSkeleton,
  SamplingStatusBadge,
  ErrorState,
  type SamplingRoundDto,
} from "@/components/sampling/SamplingStates";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// A localized static shell is impossible here: the skeleton label needs `lang`,
// but the [id] segment is not enumerable, so awaiting params outside Suspense is
// itself the runtime access. instant=false opts out of shell prerendering —
// the route renders blocking instead (documented escape hatch, BOM page pattern).
export const instant = false;

/** pdm read shape — only the fields the detail labels consume (structural). */
type StyleRow = {
  id: string;
  code: string;
  versions: { id: string; version: number; status: string }[];
};

/** Streaming child: fetch + perm reads sit inside the Suspense boundary (cacheComponents). */
async function SamplingDetail({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang: langName, id } = await params;
  if (!GUID.test(id)) notFound();
  const lang = langName as Lang;
  const dict = getDict(lang);
  const t = dict.sampling;

  const canSend = await can("smp.round.edit");
  const canDecide = await can("smp.round.approve");

  let round: SamplingRoundDto | undefined;
  let failed = false;
  try {
    round = (await apiFetch<SamplingRoundDto>(`/smp/sampling-rounds/${id}`)).data;
  } catch (e) {
    // 404 -> the not-found UI; any other failure (network, 5xx) -> the error state.
    // The prerender abort cannot land here: params and cookies (can()) are read before the try.
    if (e instanceof ApiError && e.status === 404) notFound();
    failed = true;
  }

  if (failed || !round) {
    return (
      <ErrorState
        title={t.states.error}
        body={t.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/sampling/${id}`}
        retryLabel={t.states.retry}
      />
    );
  }

  // Display label only — failure degrades to the raw styleVersionId (R-FE-7): a user
  // with smp.round.read but no pdm.style.read still gets the full round.
  let versionLabel = round.styleVersionId;
  try {
    const styles = (await apiFetch<StyleRow[]>("/pdm/styles")).data;
    for (const style of styles) {
      for (const version of style.versions) {
        if (version.id === round.styleVersionId) {
          versionLabel = `${style.code} · v${version.version}`;
        }
      }
    }
  } catch {
    // keep the raw id
  }

  // House style: raw UTC strings truncated to the minute (list + audit precedent).
  const ts = (value: string | null) => (value ? value.slice(0, 16).replace("T", " ") : "—");
  const roundTypeLabel =
    t.roundTypes[round.roundType.toLowerCase() as keyof typeof t.roundTypes] ?? round.roundType;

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
      <header className="flex flex-wrap items-center justify-between gap-2">
        <div>
          <h1 className="text-xl font-semibold tracking-tight">{round.code}</h1>
          <p dir="auto" className="mt-1 text-sm text-sidebar-foreground">{versionLabel}</p>
        </div>
        <div className="flex items-center gap-2">
          {round.status === "Draft" && canSend && (
            <Link
              href={`/${lang}/sampling/${id}/edit`}
              className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              {t.detail.edit}
            </Link>
          )}
          <SamplingStatusBadge status={round.status} dict={dict} />
        </div>
      </header>
      <section className="rounded-lg border border-border bg-card p-6">
        <h2 className="text-base font-semibold">{t.detail.facts}</h2>
        <dl className="mt-4 grid grid-cols-1 gap-x-8 gap-y-4 sm:grid-cols-2 xl:grid-cols-3">
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.code}</dt>
            <dd className="mt-0.5 font-medium">{round.code}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.styleVersion}</dt>
            <dd dir="auto" className="mt-0.5 font-medium">{versionLabel}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.roundType}</dt>
            <dd className="mt-0.5 font-medium">{roundTypeLabel}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.notes}</dt>
            <dd dir="auto" className="mt-0.5 font-medium">{round.notes ?? "—"}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.requested}</dt>
            <dd className="mt-0.5 font-medium">{ts(round.requestedAtUtc)}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.sent}</dt>
            <dd className="mt-0.5 font-medium">{ts(round.sentAtUtc)}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.decision}</dt>
            <dd className="mt-0.5 font-medium">{ts(round.decisionAtUtc)}</dd>
          </div>
        </dl>
      </section>
      {round.status === "Rejected" && round.rejectReason && (
        <section aria-labelledby="sampling-reject-title" className="rounded-lg bg-lighterror p-4">
          <div className="flex gap-3">
            <span aria-hidden="true" className="mt-0.5 text-error">
              <AlertIcon />
            </span>
            <div className="min-w-0">
              <h2 id="sampling-reject-title" className="text-sm font-semibold">{t.detail.rejectReason}</h2>
              <p dir="auto" className="mt-1 text-sm font-medium">{round.rejectReason}</p>
            </div>
          </div>
        </section>
      )}
      <SamplingActions
        lang={lang}
        dict={dict}
        roundId={round.id}
        status={round.status}
        canSend={canSend}
        canDecide={canDecide}
      />
    </div>
  );
}

export default async function SamplingDetailPage({ params }: { params: Promise<{ lang: string; id: string }> }) {
  // Only `lang` is read here so the per-language static shell can prerender; the
  // [id] value is runtime data and is consumed inside the Suspense boundary below.
  const { lang } = await params;
  return (
    <Suspense fallback={<SamplingSkeleton label={getDict(lang as Lang).sampling.states.loading} />}>
      <SamplingDetail params={params} />
    </Suspense>
  );
}
