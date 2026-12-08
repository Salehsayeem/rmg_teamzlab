"use client";

import { useActionState, useState } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import { Combobox } from "@/components/Combobox";
import { createMaterial, type MaterialFormState } from "@/lib/actions/materials";
import type { UomDto } from "@/components/boms/BomStates";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const CONTROL =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

const INITIAL: MaterialFormState = { status: "idle" };

export function MaterialForm({ lang, dict, uoms }: { lang: Lang; dict: Dict; uoms: UomDto[] }) {
  const t = dict.materials;
  const [state, formAction, pending] = useActionState(createMaterial.bind(null, lang), INITIAL);
  const [baseUomCode, setBaseUomCode] = useState("");
  const [echoedValues, setEchoedValues] = useState(state.values);
  // An error echo restores the submitted values; the combobox selection follows (no effect).
  if (echoedValues !== state.values) {
    setEchoedValues(state.values);
    if (state.values) setBaseUomCode(state.values.baseUomCode);
  }

  const fieldError = (field: string) => state.fieldErrors?.[field]?.[0];
  const describedBy = (field: string, id: string) => (fieldError(field) ? id : undefined);

  return (
    <section className="rounded-lg border border-border bg-card p-6">
      {state.status === "error" && state.message && (
        <div role="alert" className="mb-4 flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <div className="min-w-0 text-sm">
            <p className="font-medium">{state.message}</p>
          </div>
        </div>
      )}
      <form action={formAction} className="flex flex-col gap-4" noValidate>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <div>
            <label htmlFor="material-code" className="text-sm font-medium">
              {t.form.code}
            </label>
            <input
              id="material-code"
              name="code"
              type="text"
              required
              autoComplete="off"
              defaultValue={state.values?.code ?? ""}
              placeholder={t.form.codePlaceholder}
              aria-invalid={fieldError("code") ? true : undefined}
              aria-describedby={describedBy("code", "material-code-error")}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("code") && (
              <p id="material-code-error" className="mt-1 text-xs text-error">
                {fieldError("code")}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="material-name" className="text-sm font-medium">
              {t.form.name}
            </label>
            <input
              id="material-name"
              name="name"
              type="text"
              required
              autoComplete="off"
              defaultValue={state.values?.name ?? ""}
              placeholder={t.form.namePlaceholder}
              aria-invalid={fieldError("name") ? true : undefined}
              aria-describedby={describedBy("name", "material-name-error")}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("name") && (
              <p id="material-name-error" className="mt-1 text-xs text-error">
                {fieldError("name")}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="material-category" className="text-sm font-medium">
              {t.form.category}
            </label>
            <input
              id="material-category"
              name="category"
              type="text"
              autoComplete="off"
              defaultValue={state.values?.category ?? ""}
              placeholder={t.form.categoryPlaceholder}
              className={`mt-1.5 ${CONTROL}`}
            />
          </div>
          <div>
            <label htmlFor="material-uom" className="text-sm font-medium">
              {t.form.uom}
            </label>
            <Combobox
              id="material-uom"
              name="baseUomCode"
              options={uoms.map((uom) => ({ id: uom.code, label: `${uom.name} (${uom.code})` }))}
              value={baseUomCode}
              onValueChange={setBaseUomCode}
              placeholder={t.form.uomPlaceholder}
              invalid={Boolean(fieldError("baseUomCode"))}
              describedBy={describedBy("baseUomCode", "material-uom-error")}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("baseUomCode") && (
              <p id="material-uom-error" className="mt-1 text-xs text-error">{fieldError("baseUomCode")}</p>
            )}
          </div>
        </div>
        <div className="mt-2 flex items-center justify-end gap-2">
          <Link
            href={`/${lang}/materials`}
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
