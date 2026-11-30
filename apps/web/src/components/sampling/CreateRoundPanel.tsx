"use client";

import { useActionState, useMemo, useState } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import { createSamplingRound, type SamplingActionState } from "@/lib/actions/sampling";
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
}: {
  lang: Lang;
  dict: Dict;
  versions: VersionOption[];
}) {
  const t = dict.sampling;
  const [state, formAction, pending] = useActionState(createSamplingRound.bind(null, lang), INITIAL);
  const [code, setCode] = useState("");
  const [styleVersionId, setStyleVersionId] = useState("");
  const [roundType, setRoundType] = useState("");
  const [notes, setNotes] = useState("");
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
      {state.status === "error" && state.message && (
        <div role="alert" className="mb-4 flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <p className="min-w-0 text-sm font-medium">{state.message}</p>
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
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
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
          <div>
            <label htmlFor="sampling-style-version" className="text-sm font-medium">{t.form.styleVersion}</label>
            <select
              id="sampling-style-version"
              required
              value={styleVersionId}
              onChange={(e) => {
                setStyleVersionId(e.target.value);
                markTouched("styleVersionId");
              }}
              aria-invalid={problemFor("styleVersionId") ? true : undefined}
              aria-describedby={fieldError("styleVersionId") ? "sampling-style-version-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            >
              <option value="">{t.form.styleVersionPlaceholder}</option>
              {versions.map((option) => (
                <option key={option.id} value={option.id}>
                  {option.label}
                </option>
              ))}
            </select>
            {fieldError("styleVersionId") && (
              <p id="sampling-style-version-error" className="mt-1 text-xs text-error">
                {fieldError("styleVersionId")}
              </p>
            )}
          </div>
        </div>
        <div>
          <label htmlFor="sampling-round-type" className="text-sm font-medium">{t.form.roundType}</label>
          <select
            id="sampling-round-type"
            required
            value={roundType}
            onChange={(e) => {
              setRoundType(e.target.value);
              markTouched("roundType");
            }}
            aria-invalid={problemFor("roundType") ? true : undefined}
            aria-describedby={fieldError("roundType") ? "sampling-round-type-error" : undefined}
            className={`mt-1.5 ${CONTROL}`}
          >
            <option value="">{t.form.roundTypePlaceholder}</option>
            {ROUND_TYPES.map((rt) => (
              <option key={rt} value={rt}>
                {t.roundTypes[rt.toLowerCase() as keyof typeof t.roundTypes] ?? rt}
              </option>
            ))}
          </select>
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
            href={`/${lang}/sampling`}
            className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {t.form.cancel}
          </Link>
          <button
            type="submit"
            disabled={pending}
            className="flex h-10 items-center justify-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {pending ? t.form.submitting : t.form.submit}
          </button>
        </div>
      </form>
    </section>
  );
}
