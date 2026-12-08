"use client";

import { useActionState, useCallback, useEffect, useId, useRef, useState } from "react";
import Link from "next/link";
import { AlertIcon, PlusIcon } from "@/components/icons";
import { Combobox } from "@/components/Combobox";
import { addLine, createBom, release, updateLine, type BomActionState } from "@/lib/actions/boms";
import { claimOverlay, isTopmost, releaseOverlay } from "@/lib/dialogKeys";
import type { MaterialDto, UomDto } from "@/components/boms/BomStates";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const CONTROL =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring disabled:opacity-60";

const INITIAL: BomActionState = { status: "idle" };

/** Error banner with an optional reload-to-latest affordance (409 conflict). */
function ActionBanner({
  message,
  conflict,
  reloadHref,
  reloadLabel,
}: {
  message: string;
  conflict?: boolean;
  reloadHref?: string;
  reloadLabel?: string;
}) {
  return (
    <div role="alert" className="mt-4 flex gap-3 rounded-lg bg-lighterror p-4">
      <span aria-hidden="true" className="mt-0.5 text-error">
        <AlertIcon />
      </span>
      <div className="min-w-0 text-sm">
        <p className="font-medium">{message}</p>
        {conflict && reloadHref && (
          <Link href={reloadHref} className="mt-1 inline-block font-medium text-primary hover:underline">
            {reloadLabel}
          </Link>
        )}
      </div>
    </div>
  );
}

/**
 * Add-line form for a Draft BOM: material select, qty, UoM select and optional
 * waste %. Field-mapped business codes and VALIDATION_FAILED render inline with
 * aria-invalid wiring; the submit button (and controls) disable without
 * pdm.bom.edit, with a localized hint.
 */
export function AddLineForm({
  lang,
  dict,
  styleId,
  bomId,
  materials,
  uoms,
  canEdit,
}: {
  lang: Lang;
  dict: Dict;
  styleId: string;
  bomId: string;
  materials: MaterialDto[];
  uoms: UomDto[];
  canEdit: boolean;
}) {
  const t = dict.boms;
  const [state, formAction, pending] = useActionState(addLine.bind(null, lang, styleId, bomId), INITIAL);
  const [materialId, setMaterialId] = useState("");
  const [uomCode, setUomCode] = useState("");
  const [echoed, setEchoed] = useState(state.values);
  // An error echo restores the submitted combobox selections (no effect).
  if (echoed !== state.values) {
    setEchoed(state.values);
    if (state.values) {
      setMaterialId(state.values.materialId);
      setUomCode(state.values.uomCode);
    }
  }
  const fe = (field: string) => state.fieldErrors?.[field]?.[0];
  const describedBy = (field: string, id: string) => (fe(field) ? id : undefined);

  return (
    <section aria-labelledby="bom-add-line-title" className="rounded-lg border border-border bg-card p-6">
      <h2 id="bom-add-line-title" className="text-base font-semibold">{t.add.title}</h2>
      {state.status === "error" && state.message && (
        <ActionBanner message={state.message} conflict={state.conflict} reloadHref={`/${lang}/styles/${styleId}/bom`} reloadLabel={t.errors.reload} />
      )}
      <form action={formAction} className="mt-4 flex flex-col gap-4" noValidate>
        <div>
          <label htmlFor="bom-material" className="text-sm font-medium">{t.add.material}</label>
          <Combobox
            id="bom-material"
            name="materialId"
            options={materials.map((m) => ({ id: m.id, label: `${m.name} (${m.code})` }))}
            value={materialId}
            onValueChange={setMaterialId}
            placeholder={t.add.materialPlaceholder}
            disabled={!canEdit}
            invalid={Boolean(fe("materialId"))}
            describedBy={describedBy("materialId", "bom-material-error")}
            className={`mt-1.5 ${CONTROL}`}
          />
          {fe("materialId") && (
            <p id="bom-material-error" className="mt-1 text-xs text-error">{fe("materialId")}</p>
          )}
        </div>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-3">
          <div>
            <label htmlFor="bom-qty" className="text-sm font-medium">{t.add.qty}</label>
            <input
              id="bom-qty"
              name="qtyPerUnit"
              type="number"
              step="any"
              min="0"
              inputMode="decimal"
              required
              disabled={!canEdit}
              defaultValue={state.values?.qtyPerUnit ?? ""}
              aria-invalid={fe("qtyPerUnit") ? true : undefined}
              aria-describedby={describedBy("qtyPerUnit", "bom-qty-error")}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fe("qtyPerUnit") && (
              <p id="bom-qty-error" className="mt-1 text-xs text-error">{fe("qtyPerUnit")}</p>
            )}
          </div>
          <div>
            <label htmlFor="bom-uom" className="text-sm font-medium">{t.add.uom}</label>
            <Combobox
              id="bom-uom"
              name="uomCode"
              options={uoms.map((u) => ({ id: u.code, label: `${u.name} (${u.code})` }))}
              value={uomCode}
              onValueChange={setUomCode}
              placeholder={t.add.uomPlaceholder}
              disabled={!canEdit}
              invalid={Boolean(fe("uomCode"))}
              describedBy={describedBy("uomCode", "bom-uom-error")}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fe("uomCode") && (
              <p id="bom-uom-error" className="mt-1 text-xs text-error">
                {fe("uomCode")}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="material-waste" className="text-sm font-medium">{t.add.waste}</label>
            <input
              id="material-waste"
              name="wastePct"
              type="number"
              step="any"
              min="0"
              inputMode="decimal"
              disabled={!canEdit}
              defaultValue={state.values?.wastePct ?? ""}
              aria-invalid={fe("wastePct") ? true : undefined}
              aria-describedby={describedBy("wastePct", "material-waste-error")}
              className={`mt-1.5 ${CONTROL}`}
              placeholder="0"
            />
            {fe("wastePct") && (
              <p id="material-waste-error" className="mt-1 text-xs text-error">
                {fe("wastePct")}
              </p>
            )}
          </div>
        </div>
        <div className="mt-2 flex items-center justify-end gap-2">
          {!canEdit && <p className="me-auto text-xs text-sidebar-foreground">{t.perm.editHint}</p>}
          <button
            type="submit"
            disabled={pending || !canEdit}
            className="flex h-10 items-center gap-2 rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            <PlusIcon />
            {pending ? t.add.adding : t.add.add}
          </button>
        </div>
      </form>
    </section>
  );
}

/**
 * The BOM's line table with a per-row inline editor (Draft only, pdm.bom.edit
 * gated): one row edits at a time in a form under the table; material + UOM
 * ride the shared combobox, values echo back through the action state.
 */
export function BomLines({
  lang,
  dict,
  styleId,
  bomId,
  lines,
  materials,
  uoms,
  canEdit,
}: {
  lang: Lang;
  dict: Dict;
  styleId: string;
  bomId: string;
  lines: { id: string; materialId: string; qtyPerUnit: number; uomCode: string; wastePct: number; revision: number }[];
  materials: MaterialDto[];
  uoms: UomDto[];
  canEdit: boolean;
}) {
  const t = dict.boms;
  const [state, formAction, pending] = useActionState(updateLine.bind(null, lang, styleId, bomId), INITIAL);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [materialId, setMaterialId] = useState("");
  const [uomCode, setUomCode] = useState("");
  const editing = lines.find((l) => l.id === editingId) ?? null;
  const [echo, setEcho] = useState<{ id: string; values: BomActionState["values"] } | null>(null);
  const [synced, setSynced] = useState<BomActionState["values"]>();
  // One useActionState serves every row: pin an error echo to the row that was
  // open when it arrived, so opening another row never pre-fills its qty/waste
  // with that row's submitted values (no effect).
  if (synced !== state.values) {
    setSynced(state.values);
    setEcho(editingId && state.values ? { id: editingId, values: state.values } : null);
  }
  const echoValues = echo && echo.id === editing?.id ? echo.values : undefined;

  const openEdit = (line: { id: string; materialId: string; uomCode: string }) => {
    setEditingId(line.id);
    setMaterialId(line.materialId);
    setUomCode(line.uomCode);
    setEcho(null); // a fresh editor shows the row's own saved values, never a stale echo
  };

  const fe = (field: string) => state.fieldErrors?.[field]?.[0];
  const describedBy = (field: string, id: string) => (fe(field) ? id : undefined);

  return (
    <section aria-labelledby="bom-lines-title" className="rounded-lg border border-border bg-card p-6">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h2 id="bom-lines-title" className="text-base font-semibold">{t.linesTitle}</h2>
      </div>
      <div className="mt-4">
        {lines.length === 0 ? (
          <p className="py-6 text-center text-sm text-sidebar-foreground">{t.linesEmpty}</p>
        ) : (
          <table className="w-full border-collapse text-sm">
            <thead>
              <tr className="border-b border-border">
                <th scope="col" className="px-2 py-2 text-start text-sm font-medium">{t.table.material}</th>
                <th scope="col" className="px-2 py-2 text-start text-sm font-medium">{t.table.qty}</th>
                <th scope="col" className="px-2 py-2 text-start text-sm font-medium">{t.table.uom}</th>
                <th scope="col" className="px-2 py-2 text-start text-sm font-medium">{t.table.waste}</th>
                <th scope="col" className="px-2 py-2 text-start text-sm font-medium">{t.line.edit}</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((line) => {
                const material = materials.find((m) => m.id === line.materialId);
                return (
                  <tr key={line.id} className="border-b border-border last:border-b-0">
                    <td dir="auto" className="px-2 py-2.5 font-medium">{material ? material.name : line.materialId}</td>
                    <td className="px-2 py-2.5 text-sidebar-foreground">{line.qtyPerUnit}</td>
                    <td className="px-2 py-2.5 text-sidebar-foreground">{line.uomCode}</td>
                    <td className="px-2 py-2.5 text-sidebar-foreground">{line.wastePct}%</td>
                    <td className="px-2 py-2.5">
                      {canEdit && (
                        <button
                          type="button"
                          onClick={() => openEdit(line)}
                          className="font-medium text-foreground underline hover:no-underline"
                        >
                          {t.line.edit}
                        </button>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </div>
      {editing && (
        // Keyed by the row: a fresh open remounts the uncontrolled inputs with the row's own
        // values (a defaultValue change alone would leave the previous row's live DOM value).
        <div key={editing.id} className="mt-4 rounded-lg border border-border p-4">
          <form action={formAction} className="flex flex-col gap-4" noValidate>
            <input type="hidden" name="lineId" value={editing.id} />
            <input type="hidden" name="expectedRevision" value={editing.revision} />
            {state.status !== "idle" && state.message && (
              <div role="alert" className="flex gap-3 rounded-lg bg-lighterror p-4">
                <span aria-hidden="true" className="mt-0.5 text-error">
                  <AlertIcon />
                </span>
                <div className="min-w-0 text-sm">
                  <p className="font-medium">{state.message}</p>
                  {state.conflict && (
                    <Link href={`/${lang}/styles/${styleId}/bom`} className="mt-1 inline-block font-medium text-foreground underline hover:no-underline">
                      {t.errors.reload}
                    </Link>
                  )}
                </div>
              </div>
            )}
            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
              <div>
                <label htmlFor="bom-line-edit-material" className="text-sm font-medium">{t.add.material}</label>
                <Combobox
                  id="bom-line-edit-material"
                  name="materialId"
                  options={materials.map((m) => ({ id: m.id, label: `${m.name} (${m.code})` }))}
                  value={materialId}
                  onValueChange={setMaterialId}
                  placeholder={t.add.materialPlaceholder}
                  invalid={Boolean(fe("materialId"))}
                  describedBy={describedBy("materialId", "bom-line-edit-material-error")}
                  className={`mt-1.5 ${CONTROL}`}
                />
                {fe("materialId") && (
                  <p id="bom-line-edit-material-error" className="mt-1 text-xs text-error">{fe("materialId")}</p>
                )}
              </div>
              <div>
                <label htmlFor="bom-line-edit-qty" className="text-sm font-medium">{t.add.qty}</label>
                <input
                  id="bom-line-edit-qty"
                  name="qtyPerUnit"
                  type="number"
                  step="any"
                  min="0"
                  inputMode="decimal"
                  defaultValue={echoValues?.qtyPerUnit ?? String(editing.qtyPerUnit)}
                  aria-invalid={fe("qtyPerUnit") ? true : undefined}
                  aria-describedby={describedBy("qtyPerUnit", "bom-line-edit-qty-error")}
                  className={`mt-1.5 ${CONTROL}`}
                />
                {fe("qtyPerUnit") && (
                  <p id="bom-line-edit-qty-error" className="mt-1 text-xs text-error">{fe("qtyPerUnit")}</p>
                )}
              </div>
              <div>
                <label htmlFor="bom-line-edit-uom" className="text-sm font-medium">{t.add.uom}</label>
                <Combobox
                  id="bom-line-edit-uom"
                  name="uomCode"
                  options={uoms.map((u) => ({ id: u.code, label: `${u.name} (${u.code})` }))}
                  value={uomCode}
                  onValueChange={setUomCode}
                  placeholder={t.add.uomPlaceholder}
                  invalid={Boolean(fe("uomCode"))}
                  describedBy={describedBy("uomCode", "bom-line-edit-uom-error")}
                  className={`mt-1.5 ${CONTROL}`}
                />
                {fe("uomCode") && (
                  <p id="bom-line-edit-uom-error" className="mt-1 text-xs text-error">{fe("uomCode")}</p>
                )}
              </div>
              <div>
                <label htmlFor="bom-line-edit-waste" className="text-sm font-medium">{t.add.waste}</label>
                <input
                  id="bom-line-edit-waste"
                  name="wastePct"
                  type="number"
                  step="any"
                  min="0"
                  inputMode="decimal"
                  placeholder="0"
                  defaultValue={echoValues?.wastePct ?? String(editing.wastePct)}
                  aria-invalid={fe("wastePct") ? true : undefined}
                  aria-describedby={describedBy("wastePct", "bom-line-edit-waste-error")}
                  className={`mt-1.5 ${CONTROL}`}
                />
                {fe("wastePct") && (
                  <p id="bom-line-edit-waste-error" className="mt-1 text-xs text-error">{fe("wastePct")}</p>
                )}
              </div>
            </div>
            <div className="flex items-center justify-end gap-2">
              <button
                type="button"
                onClick={() => setEditingId(null)}
                className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
              >
                {t.line.cancel}
              </button>
              <button
                type="submit"
                disabled={pending}
                className="flex h-10 items-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
              >
                {pending ? t.line.saving : t.line.update}
              </button>
            </div>
          </form>
        </div>
      )}
    </section>
  );
}

/**
 * Release action with a styled inline confirm panel (release is irreversible).
 * The panel is an alertdialog: focus moves to Cancel on open and returns to the
 * Release trigger on Cancel, so keyboard/SR users get both transitions.
 * NO_LINES / BOM_REVISION_CONFLICT surface in the panel; the conflict banner
 * gains a reload-to-latest link. Button disables without pdm.bom.approve.
 */
export function ReleasePanel({
  lang,
  dict,
  styleId,
  bomId,
  canApprove,
}: {
  lang: Lang;
  dict: Dict;
  styleId: string;
  bomId: string;
  canApprove: boolean;
}) {
  const t = dict.boms;
  const [state, formAction, pending] = useActionState(release.bind(null, lang, styleId, bomId), INITIAL);
  const [open, setOpen] = useState(false);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  // The trigger and the panel are mutually exclusive branches, so the ref is
  // null while the panel is open; restore focus in an effect after the Cancel
  // commit remounts the trigger (a direct focus() call in the handler is dead).
  const restoreFocusRef = useRef(false);
  useEffect(() => {
    if (!open && restoreFocusRef.current) {
      restoreFocusRef.current = false;
      triggerRef.current?.focus();
    }
  }, [open]);
  const titleId = useId();
  const bodyId = useId();
  // Snapshot of the action state taken when the panel opens: the banner only
  // renders for state objects produced after this open, so a NO_LINES error
  // from a previous attempt cannot survive a cancel-reopen.
  const [openedState, setOpenedState] = useState<BomActionState | null>(null);
  const reloadHref = `/${lang}/styles/${styleId}/bom`;
  const cancel = useCallback(() => {
    restoreFocusRef.current = true;
    setOpen(false);
  }, []);
  // Alertdialog semantics: Escape closes (restoring focus to the trigger) and
  // Tab cycles inside the panel. The listener sits on document (not the panel's
  // own onKeyDown) so it still fires when focus has escaped the panel — that
  // case previously left Escape dead and Tab free to wander the page.
  useEffect(() => {
    if (!open) return;
    const overlay = claimOverlay();
    const onKey = (event: KeyboardEvent) => {
      // Co-open: a newer overlay (drawer, tour) owns the keys until it closes.
      if (!isTopmost(overlay)) return;
      if (event.key === "Escape") {
        event.preventDefault();
        cancel();
        return;
      }
      if (event.key !== "Tab") return;
      const panel = panelRef.current;
      if (!panel) return;
      const focusables = panel.querySelectorAll<HTMLElement>(
        "button:not([disabled]), a[href]",
      );
      if (focusables.length === 0) return;
      const first = focusables[0];
      const last = focusables[focusables.length - 1];
      if (!panel.contains(document.activeElement)) {
        // Focus escaped the dialog (e.g. to <body>): pull it back to the
        // panel edge the Tab was heading toward.
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
        return;
      }
      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        // Held auto-repeat parks at the edge instead of spinning the wrap.
        if (!event.repeat) last.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        if (!event.repeat) first.focus();
      }
    };
    document.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("keydown", onKey);
      releaseOverlay(overlay);
    };
  }, [open, cancel]);

  return (
    <div>
      {!open && (
        <div className="flex items-center gap-3">
          <button
            type="button"
            ref={triggerRef}
            onClick={() => {
              setOpenedState(state);
              setOpen(true);
            }}
            disabled={!canApprove}
            className="flex h-10 items-center gap-2 rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {t.release.release}
          </button>
          {!canApprove && <p className="text-xs text-sidebar-foreground">{t.perm.approveHint}</p>}
        </div>
      )}
      {open && (
        <div
          ref={panelRef}
          role="alertdialog"
          aria-labelledby={titleId}
          aria-describedby={bodyId}
          className="rounded-lg border border-border bg-card p-4"
        >
          <div className="flex gap-3">
            <span aria-hidden="true" className="mt-0.5 text-warning">
              <AlertIcon />
            </span>
            <div className="min-w-0">
              <p id={titleId} className="text-sm font-medium">{t.release.confirmTitle}</p>
              <p id={bodyId} className="mt-0.5 text-sm text-sidebar-foreground">{t.release.confirmBody}</p>
            </div>
          </div>
          {state.status === "error" && state.message && state !== openedState && (
            <ActionBanner message={state.message} conflict={state.conflict} reloadHref={reloadHref} reloadLabel={t.errors.reload} />
          )}
          <div className="mt-4 flex items-center justify-end gap-2">
            <button
              type="button"
              autoFocus
              onClick={cancel}
              className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              {t.release.cancel}
            </button>
            <form action={formAction}>
              <button
                type="submit"
                disabled={pending}
                className="flex h-10 items-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
              >
                {pending ? t.release.releasing : t.release.confirm}
              </button>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}

/**
 * Create-BOM panel for a style version without one. BOM_EXISTS (a concurrent
 * create) renders inline; button disables without pdm.bom.create, with hint.
 */
export function CreateBomPanel({
  lang,
  dict,
  styleId,
  styleVersionId,
  canCreate,
}: {
  lang: Lang;
  dict: Dict;
  styleId: string;
  styleVersionId: string;
  canCreate: boolean;
}) {
  const t = dict.boms;
  const [state, formAction, pending] = useActionState(createBom.bind(null, lang, styleId, styleVersionId), INITIAL);
  return (
    <section aria-label={t.create.whenNone} className="rounded-lg border border-border bg-card p-6">
      <p className="text-sm text-sidebar-foreground">{t.create.whenNone}</p>
      {state.status === "error" && state.message && (
        <ActionBanner message={state.message} />
      )}
      <form action={formAction} className="mt-4">
        <button
          type="submit"
          disabled={pending || !canCreate}
          className="flex h-10 items-center gap-2 rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          {pending ? t.create.creating : t.create.createBom}
        </button>
      </form>
      {!canCreate && <p className="mt-3 text-xs text-sidebar-foreground">{t.perm.createHint}</p>}
    </section>
  );
}
