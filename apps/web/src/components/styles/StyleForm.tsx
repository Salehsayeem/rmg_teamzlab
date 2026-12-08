"use client";

import { useRef, useState, type FormEvent } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import { Combobox } from "@/components/Combobox";
import { styleErrorText } from "@/components/styles/error-keys";
import { createStyleAction } from "@/lib/actions/styles";
import type { StyleActionResult } from "@/lib/pdm";
import type { BuyerOption } from "@/lib/pdm";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const control =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
const chip =
  "inline-flex items-center gap-1.5 rounded-full bg-lightprimary px-2.5 py-1 text-xs font-medium text-primary";
const chipRemove =
  "rounded-full text-primary/70 transition-opacity hover:opacity-70 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
const fieldError = "mt-1 text-xs text-error";

/** New-style form with the variant matrix editor: rows = color codes, columns =
 * size codes; every intersection is a variant of the style's first version.
 * The cartesian product goes into a hidden input for the create-style action,
 * which redirects to the detail page on success. */
export function StyleForm({ lang, dict, buyers, action, initial, submitLabel, cancelHref }: {
  lang: Lang;
  dict: Dict["styles"];
  buyers: BuyerOption[];
  /** Edit screens pass their bound update action; the default is the create action. */
  action?: (formData: FormData) => Promise<StyleActionResult>;
  /** Edit screens seed the Draft master fields (name/buyer); create omits it. */
  initial?: { name: string; buyerId: string; revision: number };
  submitLabel?: string;
  cancelHref?: string;
}) {
  const t = dict.form;
  const [pending, setPending] = useState(false);
  const [banner, setBanner] = useState<{ message: string; details: string[] } | null>(null);
  const [fields, setFields] = useState<Record<string, string[]>>({});
  const [colors, setColors] = useState<string[]>([]);
  const [sizes, setSizes] = useState<string[]>([]);
  const [buyerId, setBuyerId] = useState(initial?.buyerId ?? "");

  const variants = colors.flatMap((colorCode) =>
    sizes.map((sizeCode) => ({ colorCode, sizeCode })),
  );


  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;
    const formData = new FormData(event.currentTarget);
    setPending(true);
    setBanner(null);
    setFields({});
    const submit = action ?? ((fd: FormData) => createStyleAction(lang, fd));
    const result = await submit(formData);
    setPending(false);
    if (result?.code) {
      setBanner(styleErrorText(result.code, result.conflictRevision, result.errors, t.errors));
      setFields(result.fields ?? {});
    }
  }


  return (
    <form onSubmit={onSubmit} className="flex flex-col gap-6" noValidate>
      <input type="hidden" name="variants" value={JSON.stringify(variants)} />
      {initial && <input type="hidden" name="expectedRevision" value={initial.revision} />}
      {banner && (
        <div role="alert" className="flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <div className="min-w-0 text-sm">
            <p className="font-medium">{banner.message}</p>
            {banner.details.length > 0 && (
              <ul className="mt-1 list-inside list-disc text-sidebar-foreground">
                {banner.details.map((detail, idx) => (
                  <li key={`${detail}-${idx}`}>{detail}</li>
                ))}
              </ul>
            )}
          </div>
        </div>
      )}
      {buyers.length === 0 && <p className="text-sm text-error">{t.buyerMissing}</p>}
      <div className="max-w-2xl rounded-lg border border-border bg-card p-6">
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          {!initial && (
          <div>
            <label htmlFor="style-code" className="text-sm font-medium">{t.code}</label>
            <input
              id="style-code"
              name="code"
              type="text"
              placeholder={t.codePlaceholder}
              aria-invalid={fields.code?.length ? true : undefined}
              aria-describedby={fields.code?.length ? "style-code-error" : undefined}
              className={`mt-1.5 ${control}`}
            />
            {fields.code?.length ? (
              <div id="style-code-error">
                {fields.code.map((m, idx) => (
                  <p key={`${m}-${idx}`} className={fieldError}>{m}</p>
                ))}
              </div>
            ) : null}
          </div>
          )}
          <div>
            <label htmlFor="style-name" className="text-sm font-medium">{t.name}</label>
            <input
              id="style-name"
              name="name"
              type="text"
              defaultValue={initial?.name ?? ""}
              placeholder={t.namePlaceholder}
              aria-invalid={fields.name?.length ? true : undefined}
              aria-describedby={fields.name?.length ? "style-name-error" : undefined}
              className={`mt-1.5 ${control}`}
            />
            {fields.name?.length ? (
              <div id="style-name-error">
                {fields.name.map((m, idx) => (
                  <p key={`${m}-${idx}`} className={fieldError}>{m}</p>
                ))}
              </div>
            ) : null}
          </div>
          {!initial && (
          <div>
            <label htmlFor="style-season" className="text-sm font-medium">{t.season}</label>
            <input
              id="style-season"
              name="season"
              type="text"
              placeholder={t.seasonPlaceholder}
              aria-invalid={fields.season?.length ? true : undefined}
              aria-describedby={fields.season?.length ? "style-season-error" : undefined}
              className={`mt-1.5 ${control}`}
            />
            {fields.season?.length ? (
              <div id="style-season-error">
                {fields.season.map((m, idx) => (
                  <p key={`${m}-${idx}`} className={fieldError}>{m}</p>
                ))}
              </div>
            ) : null}
          </div>
          )}
          {!initial && (
          <div>
            <label htmlFor="style-category" className="text-sm font-medium">{t.category}</label>
            <input
              id="style-category"
              name="category"
              type="text"
              placeholder={t.categoryPlaceholder}
              aria-invalid={fields.category?.length ? true : undefined}
              aria-describedby={fields.category?.length ? "style-category-error" : undefined}
              className={`mt-1.5 ${control}`}
            />
            {fields.category?.length ? (
              <div id="style-category-error">
                {fields.category.map((m, idx) => (
                  <p key={`${m}-${idx}`} className={fieldError}>{m}</p>
                ))}
              </div>
            ) : null}
          </div>
          )}
          <div>
            <label htmlFor="style-buyer" className="text-sm font-medium">{t.buyer}</label>
            <Combobox
              id="style-buyer"
              name="buyerId"
              options={buyers.map((b) => ({ id: b.id, label: `${b.code} — ${b.name}` }))}
              value={buyerId}
              onValueChange={setBuyerId}
              placeholder={t.buyerPlaceholder}
              invalid={fields.buyerId?.length ? true : undefined}
              describedBy={fields.buyerId?.length ? "style-buyer-error" : undefined}
              className={`mt-1.5 ${control}`}
            />
            {fields.buyerId?.length ? (
              <div id="style-buyer-error">
                {fields.buyerId.map((m, idx) => (
                  <p key={`${m}-${idx}`} className={fieldError}>{m}</p>
                ))}
              </div>
            ) : null}
          </div>
        </div>

        {!initial && (
        <div className="mt-6 rounded-lg border border-border p-4">
          <div className="flex flex-wrap items-baseline justify-between gap-2">
            <span className="text-sm font-medium">{t.matrix}</span>
            <span className="text-xs text-sidebar-foreground">
              {t.variantCount.replace("{n}", String(variants.length))}
            </span>
          </div>
          <p className="mt-1 text-xs text-sidebar-foreground">{t.matrixHint}</p>
          {fields.variants?.length ? (
            <div id="style-variants-error" role="alert">
              {fields.variants.map((m, idx) => (
                <p key={`${m}-${idx}`} className={fieldError}>{m}</p>
              ))}
            </div>
          ) : null}

          <div className="mt-3 grid grid-cols-1 gap-4 sm:grid-cols-2">
            <ChipEditor codes={colors} setCodes={setColors} label={t.colors} placeholder={t.colorPlaceholder} addLabel={t.addColor} removeLabel={t.remove} errorId={fields.variants?.length ? "style-variants-error" : undefined} />
            <ChipEditor codes={sizes} setCodes={setSizes} label={t.sizes} placeholder={t.sizePlaceholder} addLabel={t.addSize} removeLabel={t.remove} errorId={fields.variants?.length ? "style-variants-error" : undefined} />
          </div>

          {variants.length > 0 ? (
            <div className="mt-4 overflow-x-auto">
              <table className="w-full border-collapse text-sm">
                <thead>
                  <tr>
                    <th scope="col" className="border-b border-border px-2 py-2" aria-label={t.colors} />
                    {sizes.map((s) => (
                      <th key={s} scope="col" className="border-b border-border px-2 py-2 text-start font-medium">{s}</th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {colors.map((c) => (
                    <tr key={c} className="border-b border-border last:border-b-0">
                      <th scope="row" className="px-2 py-2 text-start font-medium">{c}</th>
                      {sizes.map((s) => (
                        <td key={s} className="px-2 py-2">
                          <span className="flex items-center gap-2">
                            <span aria-hidden="true" className="size-3 rounded-sm bg-primary" />
                            <span className="sr-only">{`${c} / ${s}`}</span>
                          </span>
                        </td>
                      ))}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            <p className="mt-3 text-sm text-sidebar-foreground">{t.matrixEmpty}</p>
          )}
        </div>
        )}

        <div className="mt-6 flex items-center gap-3">
          <button
            type="submit"
            disabled={pending || buyers.length === 0}
            className="flex h-10 items-center justify-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {submitLabel
              ? (pending ? t.saving : submitLabel)
              : (pending ? t.submitting : t.submit)}
          </button>
          <Link
            href={cancelHref ?? `/${lang}/styles`}
            className="inline-flex h-10 items-center rounded-lg border border-input px-4 text-sm font-medium transition-opacity hover:opacity-80 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {t.cancel}
          </Link>
        </div>
      </div>
    </form>
  );
}

/** Chip editor for one matrix axis (color codes / size codes): text input +
 * add button, added codes render as removable chips. Enter adds instead of
 * submitting the surrounding form. */
function ChipEditor({ codes, setCodes, label, placeholder, addLabel, removeLabel, errorId }: {
  codes: string[];
  setCodes: (next: string[]) => void;
  label: string;
  placeholder: string;
  addLabel: string;
  removeLabel: string;
  errorId?: string;
}) {
  const [value, setValue] = useState("");
  const groupRef = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  // Removing a chip unmounts its button; refocus the next sibling chip's
  // remove button, the group, or (when no chips remain) the input so focus
  // never drops to <body>.
  function remove(code: string) {
    const idx = codes.indexOf(code);
    setCodes(codes.filter((c) => c !== code));
    requestAnimationFrame(() => {
      const group = groupRef.current;
      if (!group) {
        inputRef.current?.focus();
        return;
      }
      const chips = group.querySelectorAll<HTMLButtonElement>("button");
      const target = chips[Math.min(idx, chips.length - 1)];
      if (target) target.focus();
      else group.focus();
    });
  }
  function apply() {
    const code = value.trim();
    if (!code || codes.includes(code)) return;
    setCodes([...codes, code]);
    setValue("");
  }
  return (
    <div>
      <span className="text-sm font-medium">{label}</span>
      {codes.length > 0 && (
        <div ref={groupRef} tabIndex={-1} className="mt-2 flex flex-wrap gap-2 rounded-lg focus:outline-2 focus:outline-offset-2 focus:outline-ring">
          {codes.map((code) => (
            <span key={code} className={chip}>
              {code}
              <button
                type="button"
                onClick={() => remove(code)}
                aria-label={`${removeLabel} ${code}`}
                className={chipRemove}
              >
                ×
              </button>
            </span>
          ))}
        </div>
      )}
      <div className="mt-2 flex gap-2">
        <input
          type="text"
          value={value}
          onChange={(e) => setValue(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === "Enter") {
              e.preventDefault();
              apply();
            }
          }}
          placeholder={placeholder}
          aria-label={label}
          aria-describedby={errorId}
          ref={inputRef}
          className={control}
        />
        <button
          type="button"
          onClick={apply}
          className="inline-flex h-10 shrink-0 items-center rounded-lg border border-input px-4 text-sm font-medium transition-opacity hover:opacity-80 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          {addLabel}
        </button>
      </div>
    </div>
  );
}
