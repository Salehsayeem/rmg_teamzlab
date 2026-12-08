import { notFound } from "next/navigation";
import Link from "next/link";
import { apiFetch, ApiError } from "@/lib/api";
import { getPerms } from "@/lib/auth";
import { StyleForm } from "@/components/styles/StyleForm";
import { updateStyleAction } from "@/lib/actions/styles";
import { getDict, isLang, type Lang } from "@/lib/i18n/getDict";
import type { StyleDto } from "@/lib/pdm";

/**
 * Style edit (Draft master fields only): name + buyer, mirroring the detail
 * page's blocking-route shape. Unknown ids 404; non-Draft styles are refused
 * with the shared invalid-state copy (the state machine is the real gate).
 */
export const instant = false;

export default async function StyleEditPage({ params }: { params: Promise<{ lang: Lang; id: string }> }) {
  const { lang, id } = await params;
  if (!isLang(lang)) notFound();
  const dict = getDict(lang);
  const d = dict.styles;
  const perms = await getPerms();

  if (!perms.includes("pdm.style.edit")) {
    return (
      <p role="alert" className="rounded-lg border border-border bg-card p-6 text-sm">
        {d.form.errors.permissionDenied}
      </p>
    );
  }

  let style: StyleDto;
  try {
    ({ data: style } = await apiFetch<StyleDto>(`/pdm/styles/${id}`));
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) notFound();
    const s = d.states;
    return (
      <div role="alert" className="flex flex-col items-center gap-3 py-10 text-center">
        <p className="text-sm font-medium">{s.error}</p>
        <Link href={`/${lang}/styles/${id}/edit`} replace className="text-sm font-medium text-foreground underline hover:no-underline">
          {s.retry}
        </Link>
      </div>
    );
  }

  if (style.status !== "Draft") {
    return (
      <p role="alert" className="rounded-lg border border-border bg-card p-6 text-sm">
        {d.form.errors.invalidState}
      </p>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <Link href={`/${lang}/styles/${id}`} className="text-sm text-sidebar-foreground transition-colors hover:text-foreground">
        {d.backToList}
      </Link>
      <header>
        <h1 className="text-xl font-semibold tracking-tight" dir="auto">
          {d.form.editTitle} — {style.code}
        </h1>
      </header>
      <StyleForm
        lang={lang}
        dict={d}
        buyers={(await apiFetch<{ id: string; code: string; name: string }[]>("/ord/buyers?pageSize=100")).data}
        action={updateStyleAction.bind(null, lang, id)}
        initial={{ name: style.name, buyerId: style.buyerId, revision: style.revision }}
        submitLabel={d.form.update}
        cancelHref={`/${lang}/styles/${id}`}
      />
    </div>
  );
}
