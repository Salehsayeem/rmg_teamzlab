"use client";

import { useActionState, useMemo, useState } from "react";
import Link from "next/link";
import { AlertIcon, PlusIcon } from "@/components/icons";
import { Combobox } from "@/components/Combobox";
import { createCosting, type CostingActionState } from "@/lib/actions/costing";
import { costingTotals, formatPct, formatTotalMoney, lineAmount, type CostHead } from "@/lib/costing";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const CONTROL =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

/** One selectable approved style version (`{style.code} · v{n}`). */
export type VersionOption = { id: string; label: string };
export type MaterialOption = { id: string; label: string };
export type UomOption = { code: string; label: string };

type LineState = {
  costHead: CostHead;
  materialId: string;
  description: string;
  samMinutes: string;
  qty: string;
  uomCode: string;
  rate: string;
};

const HEADS: CostHead[] = ["Material", "Labor", "Other"];

const INITIAL: CostingActionState = { status: "idle" };

export function CostingForm({
  lang,
  dict,
  versions,
  materials,
  uoms,
}: {
  lang: Lang;
  dict: Dict;
  versions: VersionOption[];
  materials: MaterialOption[];
  uoms: UomOption[];
}) {
  const t = dict.costing;
  const [state, formAction, pending] = useActionState(createCosting.bind(null, lang), INITIAL);
  const [code, setCode] = useState("");
  const [styleVersionId, setStyleVersionId] = useState("");
  const [currency, setCurrency] = useState("USD");
  const [quotedPrice, setQuotedPrice] = useState("");
  const [overheadPct, setOverheadPct] = useState("");
  const [commissionPct, setCommissionPct] = useState("");
  const [lines, setLines] = useState<LineState[]>([
    { costHead: "Material", materialId: "", description: "", samMinutes: "", qty: "", uomCode: "", rate: "" },
  ]);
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

  const setLine = (i: number, patch: Partial<LineState>) =>
    setLines(lines.map((line, j) => (j === i ? { ...line, ...patch } : line)));

  // Serialize the controlled state into the wire shape (CostSheetCreateRequest):
  // by cost head — Material carries material/uom/qty, Labor carries SAM minutes and an
  // optional description of the work, Other carries qty + description; not-applicable
  // fields go out as nulls.
  const payload = JSON.stringify({
    code: code.trim(),
    styleVersionId,
    currency: currency.trim().toUpperCase(),
    quotedPrice: Number(quotedPrice || 0),
    overheadPct: Number(overheadPct || 0),
    commissionPct: Number(commissionPct || 0),
    lines: lines.map((line) => {
      const rate = Number(line.rate || 0);
      if (line.costHead === "Material") {
        return {
          costHead: line.costHead,
          materialId: line.materialId || null,
          description: null,
          samMinutes: null,
          qty: Number(line.qty || 0),
          uomCode: line.uomCode || null,
          rate,
        };
      }
      if (line.costHead === "Labor") {
        return {
          costHead: line.costHead,
          materialId: null,
          description: line.description.trim() || null,
          samMinutes: Number(line.samMinutes || 0),
          qty: null,
          uomCode: null,
          rate,
        };
      }
      return {
        costHead: "Other" as const,
        materialId: null,
        description: line.description.trim() || null,
        samMinutes: null,
        qty: Number(line.qty || 0),
        uomCode: null,
        rate,
      };
    }),
  });

  // One Idempotency-Key per logical submission: stable while the payload is
  // unchanged (a retry after a lost response replays), regenerated whenever any
  // field edit changes the payload (that is a new logical attempt).
  // The payload IS the invalidation key (regenerate when it changes), not data the uuid reads.
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const idempotencyKey = useMemo(() => crypto.randomUUID(), [payload]);

  const fieldError = (field: string) => state.fieldErrors?.[field]?.[0];
  // Server errors keyed under `lines[i]...` (VALIDATION_FAILED / QTY_POSITIVE shape)
  // render inside the matching line block — house pattern: nested-key collection.
  const lineServerErrors = (i: number) =>
    Object.entries(state.fieldErrors ?? {})
      .filter(([key]) => key === `lines[${i}]` || key.startsWith(`lines[${i}].`))
      .flatMap(([, messages]) => messages);

  // Live preview totals — identical math to the server's CostingMath.Compute
  // (lib/costing costingTotals, vitest-covered): amount = (qty ?? samMinutes) × rate,
  // landed on the stored 4-dp precision first so the preview shows the saved sheet's numbers.
  const amounts = lines.map((line) =>
    lineAmount(Number(line.costHead === "Labor" ? line.samMinutes : line.qty) || 0, Number(line.rate) || 0),
  );
  const totals = costingTotals(amounts, Number(overheadPct || 0), Number(commissionPct || 0), quotedPrice === "" ? 0 : Number(quotedPrice));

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
            <label htmlFor="costing-code" className="text-sm font-medium">{t.form.code}</label>
            <input
              id="costing-code"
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
              aria-describedby={fieldError("code") ? "costing-code-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("code") && (
              <p id="costing-code-error" className="mt-1 text-xs text-error">
                {fieldError("code")}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="costing-style-version" className="text-sm font-medium">{t.form.styleVersion}</label>
            <Combobox
              id="costing-style-version"
              options={versions.map((option) => ({ id: option.id, label: option.label }))}
              value={styleVersionId}
              onValueChange={(id) => {
                setStyleVersionId(id);
                markTouched("styleVersionId");
              }}
              placeholder={t.form.styleVersionPlaceholder}
              invalid={problemFor("styleVersionId") ? true : undefined}
              describedBy={fieldError("styleVersionId") ? "costing-style-version-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("styleVersionId") && (
              <p id="costing-style-version-error" className="mt-1 text-xs text-error">
                {fieldError("styleVersionId")}
              </p>
            )}
          </div>
        </div>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-3">
          <div>
            <label htmlFor="costing-currency" className="text-sm font-medium">{t.form.currency}</label>
            <input
              id="costing-currency"
              type="text"
              required
              autoComplete="off"
              value={currency}
              onChange={(e) => {
                setCurrency(e.target.value);
                markTouched("currency");
              }}
              aria-invalid={problemFor("currency") ? true : undefined}
              aria-describedby={fieldError("currency") ? "costing-currency-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("currency") && (
              <p id="costing-currency-error" className="mt-1 text-xs text-error">
                {fieldError("currency")}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="costing-quoted" className="text-sm font-medium">{t.form.quotedPrice}</label>
            <input
              id="costing-quoted"
              type="number"
              min="0"
              step="any"
              value={quotedPrice}
              onChange={(e) => {
                setQuotedPrice(e.target.value);
                markTouched("quotedPrice");
              }}
              aria-invalid={problemFor("quotedPrice") ? true : undefined}
              aria-describedby={fieldError("quotedPrice") ? "costing-quoted-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("quotedPrice") && (
              <p id="costing-quoted-error" className="mt-1 text-xs text-error">
                {fieldError("quotedPrice")}
              </p>
            )}
          </div>
          <div className="grid grid-cols-2 gap-4">
            <div>
              <label htmlFor="costing-overhead" className="text-sm font-medium">{t.form.overheadPct}</label>
              <input
                id="costing-overhead"
                type="number"
                min="0"
                step="any"
                value={overheadPct}
                onChange={(e) => {
                  setOverheadPct(e.target.value);
                  markTouched("overheadPct");
                }}
                aria-invalid={problemFor("overheadPct") ? true : undefined}
                aria-describedby={fieldError("overheadPct") ? "costing-overhead-error" : undefined}
                className={`mt-1.5 ${CONTROL}`}
              />
              {fieldError("overheadPct") && (
                <p id="costing-overhead-error" className="mt-1 text-xs text-error">
                  {fieldError("overheadPct")}
                </p>
              )}
            </div>
            <div>
              <label htmlFor="costing-commission" className="text-sm font-medium">{t.form.commissionPct}</label>
              <input
                id="costing-commission"
                type="number"
                min="0"
                step="any"
                value={commissionPct}
                onChange={(e) => {
                  setCommissionPct(e.target.value);
                  markTouched("commissionPct");
                }}
                aria-invalid={problemFor("commissionPct") ? true : undefined}
                aria-describedby={fieldError("commissionPct") ? "costing-commission-error" : undefined}
                className={`mt-1.5 ${CONTROL}`}
              />
              {fieldError("commissionPct") && (
                <p id="costing-commission-error" className="mt-1 text-xs text-error">
                  {fieldError("commissionPct")}
                </p>
              )}
            </div>
          </div>
        </div>
        <div>
          <p className="text-sm font-medium">{t.form.lines}</p>
          <div className="mt-3 flex flex-col gap-4">
            {lines.map((line, i) => {
              // Per-field server errors (VALIDATION_FAILED / QTY_POSITIVE key `lines[i].field`).
              const fe = (field: string) => fieldError(`lines[${i}].${field}`);
              const describedBy = (field: string) => (fe(field) ? `costing-line-${i}-errors` : undefined);
              return (
              <div key={i} className="rounded-lg border border-border p-4">
                <div className="flex items-center justify-between">
                  <p className="text-sm font-medium">
                    {t.form.line} {i + 1}
                  </p>
                  {lines.length > 1 && (
                    <button
                      type="button"
                      aria-label={`${t.form.removeLine} ${t.form.line} ${i + 1}`}
                      onClick={() => setLines(lines.filter((_, j) => j !== i))}
                      className="relative flex h-8 items-center rounded-lg border border-border px-2.5 text-xs font-medium text-sidebar-foreground transition-colors after:absolute after:-inset-2 after:content-[''] hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                    >
                      {t.form.removeLine}
                    </button>
                  )}
                </div>
                <div className="mt-3 grid grid-cols-1 gap-4 sm:grid-cols-3">
                  <div>
                    <label htmlFor={`costing-line-${i}-head`} className="text-sm font-medium">{t.form.costHead}</label>
                    <Combobox
                      id={`costing-line-${i}-head`}
                      options={HEADS.map((head) => ({
                        id: head,
                        label: t.heads[head.toLowerCase() as keyof typeof t.heads],
                      }))}
                      value={line.costHead}
                      onValueChange={(v) => {
                        markTouched(`line${i}`);
                        setLine(i, { costHead: v as CostHead });
                      }}
                      invalid={fe("costHead") ? true : undefined}
                      describedBy={describedBy("costHead")}
                      className={`mt-1.5 ${CONTROL}`}
                    />
                  </div>
                  {line.costHead === "Material" && (
                    <>
                      <div>
                        <label htmlFor={`costing-line-${i}-material`} className="text-sm font-medium">{t.form.material}</label>
                        <Combobox
                          id={`costing-line-${i}-material`}
                          options={materials.map((option) => ({ id: option.id, label: option.label }))}
                          value={line.materialId}
                          onValueChange={(v) => {
                            markTouched(`line${i}`);
                            setLine(i, { materialId: v });
                          }}
                          placeholder={t.form.materialPlaceholder}
                          invalid={fe("materialId") ? true : undefined}
                          describedBy={describedBy("materialId")}
                          className={`mt-1.5 ${CONTROL}`}
                        />
                      </div>
                      <div>
                        <label htmlFor={`costing-line-${i}-uom`} className="text-sm font-medium">{t.form.uom}</label>
                        <Combobox
                          id={`costing-line-${i}-uom`}
                          options={uoms.map((uom) => ({ id: uom.code, label: uom.label }))}
                          value={line.uomCode}
                          onValueChange={(v) => {
                            markTouched(`line${i}`);
                            setLine(i, { uomCode: v });
                          }}
                          placeholder={t.form.uomPlaceholder}
                          invalid={fe("uomCode") ? true : undefined}
                          describedBy={describedBy("uomCode")}
                          className={`mt-1.5 ${CONTROL}`}
                        />
                      </div>
                      <div>
                        <label htmlFor={`costing-line-${i}-qty`} className="text-sm font-medium">{t.form.qty}</label>
                        <input
                          id={`costing-line-${i}-qty`}
                          type="number"
                          min="0"
                          step="any"
                          required
                          value={line.qty}
                          aria-invalid={fe("qty") ? true : undefined}
                          aria-describedby={describedBy("qty")}
                          onChange={(e) => {
                            markTouched(`line${i}`);
                            setLine(i, { qty: e.target.value });
                          }}
                          className={`mt-1.5 ${CONTROL}`}
                        />
                      </div>
                    </>
                  )}
                  {line.costHead === "Labor" && (
                    <>
                      <div>
                        <label htmlFor={`costing-line-${i}-sam`} className="text-sm font-medium">{t.form.samMinutes}</label>
                        <input
                          id={`costing-line-${i}-sam`}
                          type="number"
                          min="0"
                          step="any"
                          required
                          value={line.samMinutes}
                          aria-invalid={fe("samMinutes") ? true : undefined}
                          aria-describedby={describedBy("samMinutes")}
                          onChange={(e) => {
                            markTouched(`line${i}`);
                            setLine(i, { samMinutes: e.target.value });
                          }}
                          className={`mt-1.5 ${CONTROL}`}
                        />
                      </div>
                      {/* What the work is ("Cutting & sewing SAM") — the detail table shows it. */}
                      <div>
                        <label htmlFor={`costing-line-${i}-desc`} className="text-sm font-medium">{t.form.description}</label>
                        <input
                          id={`costing-line-${i}-desc`}
                          type="text"
                          dir="auto"
                          value={line.description}
                          aria-invalid={fe("description") ? true : undefined}
                          aria-describedby={describedBy("description")}
                          onChange={(e) => {
                            markTouched(`line${i}`);
                            setLine(i, { description: e.target.value });
                          }}
                          className={`mt-1.5 ${CONTROL}`}
                        />
                      </div>
                    </>
                  )}
                  {line.costHead === "Other" && (
                    <>
                      <div>
                        <label htmlFor={`costing-line-${i}-desc`} className="text-sm font-medium">{t.form.description}</label>
                        <input
                          id={`costing-line-${i}-desc`}
                          type="text"
                          required
                          value={line.description}
                          aria-invalid={fe("description") ? true : undefined}
                          aria-describedby={describedBy("description")}
                          onChange={(e) => {
                            markTouched(`line${i}`);
                            setLine(i, { description: e.target.value });
                          }}
                          className={`mt-1.5 ${CONTROL}`}
                        />
                      </div>
                      <div>
                        <label htmlFor={`costing-line-${i}-qty`} className="text-sm font-medium">{t.form.qty}</label>
                        <input
                          id={`costing-line-${i}-qty`}
                          type="number"
                          min="0"
                          step="any"
                          required
                          value={line.qty}
                          onChange={(e) => {
                            markTouched(`line${i}`);
                            setLine(i, { qty: e.target.value });
                          }}
                          className={`mt-1.5 ${CONTROL}`}
                        />
                      </div>
                    </>
                  )}
                  <div>
                    <label htmlFor={`costing-line-${i}-rate`} className="text-sm font-medium">{t.form.rate}</label>
                    <input
                      id={`costing-line-${i}-rate`}
                      type="number"
                      min="0"
                      step="any"
                      required
                      value={line.rate}
                      aria-invalid={fe("rate") ? true : undefined}
                      aria-describedby={describedBy("rate")}
                      onChange={(e) => {
                        markTouched(`line${i}`);
                        setLine(i, { rate: e.target.value });
                      }}
                      className={`mt-1.5 ${CONTROL}`}
                    />
                  </div>
                </div>
                {(() => {
                  const lineErrors = lineServerErrors(i);
                  return lineErrors.length > 0 ? (
                    <ul
                      id={`costing-line-${i}-errors`}
                      role="alert"
                      className="mt-2 list-inside list-disc text-xs text-error"
                    >
                      {lineErrors.map((msg, idx) => (
                        <li key={`${msg}-${idx}`}>{msg}</li>
                      ))}
                    </ul>
                  ) : null;
                })()}
              </div>
              );
            })}
          </div>
          <button
            type="button"
            onClick={() =>
              setLines([
                ...lines,
                { costHead: "Material", materialId: "", description: "", samMinutes: "", qty: "", uomCode: "", rate: "" },
              ])
            }
            className="mt-3 inline-flex h-10 items-center gap-2 rounded-lg border border-border px-3 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            <PlusIcon />
            {t.form.addLine}
          </button>
        </div>
        {/* Exact totals (4-dp amounts, up to 6 dp under the percentages): the quote is typed
            against the very total the approve floor guard compares it with. */}
        <div className="rounded-lg bg-muted p-4" aria-live="polite">
          <p className="text-sm font-medium">{t.form.preview}</p>
          <dl className="mt-3 grid grid-cols-2 gap-x-6 gap-y-2 text-sm sm:grid-cols-3">
            <div className="flex justify-between gap-2">
              <dt className="text-sidebar-foreground">{t.detail.totals.directCost}</dt>
              <dd className="font-medium">{formatTotalMoney(totals.directCost, currency)}</dd>
            </div>
            <div className="flex justify-between gap-2">
              <dt className="text-sidebar-foreground">{t.detail.totals.overhead}</dt>
              <dd className="font-medium">{formatTotalMoney(totals.overheadAmount, currency)}</dd>
            </div>
            <div className="flex justify-between gap-2">
              <dt className="text-sidebar-foreground">{t.detail.totals.commission}</dt>
              <dd className="font-medium">{formatTotalMoney(totals.commissionAmount, currency)}</dd>
            </div>
            <div className="flex justify-between gap-2">
              <dt className="text-sidebar-foreground">{t.detail.totals.totalCost}</dt>
              <dd className="font-medium">{formatTotalMoney(totals.totalCost, currency)}</dd>
            </div>
            <div className="flex justify-between gap-2">
              <dt className="text-sidebar-foreground">{t.detail.totals.margin}</dt>
              <dd className="font-medium">{formatTotalMoney(totals.marginAmount, currency)}</dd>
            </div>
            <div className="flex justify-between gap-2">
              <dt className="text-sidebar-foreground">{t.detail.totals.marginPct}</dt>
              <dd className="font-medium">{totals.marginPct === null ? "—" : `${formatPct(totals.marginPct)}%`}</dd>
            </div>
          </dl>
        </div>
        <div className="mt-2 flex items-center justify-end gap-2">
          <Link
            href={`/${lang}/costing`}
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
