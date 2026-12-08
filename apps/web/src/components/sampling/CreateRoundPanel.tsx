"use client";

import { useActionState, useMemo, useState } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import { Combobox } from "@/components/Combobox";
import { createSamplingRound, updateSamplingRound, type SamplingActionState } from "@/lib/actions/sampling";
import { ROUND_TYPES } from "@/lib/sampling";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const CONTROL =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

/** One selectable approved style version (`{style.code} · v{n}`; raw id on reference degrade). */
export type VersionOption = { id: string; label: string };

const INITIAL: SamplingActionState = { status: "idle" };

export function CreateRoundPanel({
  lang,
  dict,
  versions,
  action,
  initial,
  submitLabel,
  cancelHref,
}: {
  lang: Lang;
  dict: Dict;
  versions: VersionOption[];
  /** Edit screens pass their bound update action; the default is the create action. */
  action?: (state: SamplingActionState, formData: FormData) => Promise<SamplingActionState>;
  /** Edit screens seed the Draft round's fields; create omits it. */
  initial?: { styleVersionId: string; roundType: string; notes: string; revision: number };
  submitLabel?: string;
  cancelHref?: string;
}) {
  const t = dict.sampling;
  const [state, formAction, pending] = useActionState(
    (action ?? createSamplingRound.bind(null, lang)) as (
      state: SamplingActionState,
      formData: FormData,
    ) => Promise<SamplingActionState>,
    INITIAL,
  );
  const [code, setCode] = useState("");
  const [styleVersionId, setStyleVersionId] = useState(initial?.styleVersionId ?? "");
  const [roundType, setRoundType] = useState(initial?.roundType ?? "");
  const [notes, setNotes] = useState(initial?.notes ?? "");
  // Problem messages stay hidden on a pristine form; the first submit attempt
  // (or a touch of the offending field) reveals them.
  const [attempted, setAttempted] = useState(false);
  const [touched, setTouched] = useState<Set<string>>(new Set());
  const markTouched = (scope: string) =>
    setTouched((prev) => {
      if (prev.has(scope)) return prev;
      const next = new Set(prev);
      next.add(scope);
      return next;
    });

  // Serialize the controlled state into the wire shape (SamplingRoundCreateRequest):
  // optional text fields go out as nulls when empty; the server is the validator.
  const payload = JSON.stringify({
    code: code.trim() || null,
    styleVersionId,
    roundType: roundType || null,
    notes: notes.trim() || null,
  });

  // One Idempotency-Key per logical submission: stable while the payload is
  // unchanged (a retry after a lost response replays), regenerated whenever any
  // field edit changes the payload (that is a new logical attempt).
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const idempotencyKey = useMemo(() => crypto.randomUUID(), [payload]);

  const fieldError = (field: string) => state.fieldErrors?.[field]?.[0];
  const revealed = (scope: string) => attempted || touched.has(scope);
  const problemFor = (scope: string) => (revealed(scope) ? fieldError(scope) : undefined);

  return (
    <section className="rounded-lg border border-border bg-card p-6">
      {state.status !== "idle" && state.message && (
        <div role="alert" className="mb-4 flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <div className="min-w-0 text-sm">
            <p className="font-medium">{state.message}</p>
            {state.conflict && (
              <Link href={cancelHref ?? `/${lang}/sampling`} className="mt-1 inline-block font-medium text-foreground underline hover:no-underline">
                {t.detail.back}
              </Link>
            )}
          </div>
        </div>
      )}
      <form
        action={formAction}
        onSubmit={() => {
          // The first submit attempt reveals touched-gated markers and server
          // field errors (the form is noValidate; the server is the validator).
          setAttempted(true);
        }}
        className="flex flex-col gap-4"
        noValidate
      >
        <input type="hidden" name="payload" value={payload} />
        <input type="hidden" name="idempotencyKey" value={idempotencyKey} />
        {initial && <input type="hidden" name="expectedRevision" value={initial.revision} />}
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          {!initial && (
          <div>
            <label htmlFor="sampling-code" className="text-sm font-medium">{t.form.code}</label>
            <input
              id="sampling-code"
              type="text"
              required
              autoComplete="off"
              placeholder={t.form.codePlaceholder}
              value={code}
              onChange={(e) => {
                setCode(e.target.value);
                markTouched("code");
              }}
              aria-invalid={problemFor("code") ? true : undefined}
              aria-describedby={fieldError("code") ? "sampling-code-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("code") && (
              <p id="sampling-code-error" className="mt-1 text-xs text-error">
                {fieldError("code")}
              </p>
            )}
          </div>
          )}
          <div>
            <label htmlFor="sampling-style-version" className="text-sm font-medium">{t.form.styleVersion}</label>
            <Combobox
              id="sampling-style-version"
              options={versions.map((option) => ({ id: option.id, label: option.label }))}
              value={styleVersionId}
              onValueChange={(id) => {
                setStyleVersionId(id);
                markTouched("styleVersionId");
              }}
              placeholder={t.form.styleVersionPlaceholder}
              invalid={problemFor("styleVersionId") ? true : undefined}
              describedBy={fieldError("styleVersionId") ? "sampling-style-version-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("styleVersionId") && (
              <p id="sampling-style-version-error" className="mt-1 text-xs text-error">
                {fieldError("styleVersionId")}
              </p>
            )}
          </div>
        </div>
        <div>
          <label htmlFor="sampling-round-type" className="text-sm font-medium">{t.form.roundType}</label>
          <Combobox
            id="sampling-round-type"
            options={ROUND_TYPES.map((rt) => ({
              id: rt,
              label: t.roundTypes[rt.toLowerCase() as keyof typeof t.roundTypes] ?? rt,
            }))}
            value={roundType}
            onValueChange={(v) => {
              setRoundType(v);
              markTouched("roundType");
            }}
            placeholder={t.form.roundTypePlaceholder}
            invalid={problemFor("roundType") ? true : undefined}
            describedBy={fieldError("roundType") ? "sampling-round-type-error" : undefined}
            className={`mt-1.5 ${CONTROL}`}
          />
          {fieldError("roundType") && (
            <p id="sampling-round-type-error" className="mt-1 text-xs text-error">
              {fieldError("roundType")}
            </p>
          )}
        </div>
        <div>
          <label htmlFor="sampling-notes" className="text-sm font-medium">{t.form.notes}</label>
          <textarea
            id="sampling-notes"
            rows={3}
            placeholder={t.form.notesPlaceholder}
            value={notes}
            onChange={(e) => {
              setNotes(e.target.value);
              markTouched("notes");
            }}
            aria-invalid={problemFor("notes") ? true : undefined}
            aria-describedby={fieldError("notes") ? "sampling-notes-error" : undefined}
            className="mt-1.5 min-h-20 w-full rounded-lg border border-input bg-background p-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          />
          {fieldError("notes") && (
            <p id="sampling-notes-error" className="mt-1 text-xs text-error">
              {fieldError("notes")}
            </p>
          )}
        </div>
        <div className="mt-2 flex items-center justify-end gap-2">
          <Link
            href={cancelHref ?? `/${lang}/sampling`}
            className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {t.form.cancel}
          </Link>
          <button
            type="submit"
            disabled={pending}
            className="flex h-10 items-center justify-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {submitLabel
              ? (pending ? t.form.saving : submitLabel)
              : (pending ? t.form.submitting : t.form.submit)}
          </button>
        </div>
      </form>
    </section>
  );
}
