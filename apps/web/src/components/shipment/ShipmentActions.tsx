"use client";

import { useCallback, useEffect, useId, useRef, useState, useTransition } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import {
  deliverShipment,
  dispatchShipment,
  type ShipmentActionState,
} from "@/lib/actions/shipment";
import { claimOverlay, isTopmost, releaseOverlay } from "@/lib/dialogKeys";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const BTN =
  "flex h-10 items-center gap-2 rounded-lg px-4 text-sm font-medium transition-opacity focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
const GHOST =
  "flex h-10 items-center gap-2 rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

export type ShipmentActionsProps = {
  lang: Lang;
  dict: Dict;
  shipmentId: string;
  status: string;
  canDispatch: boolean;
  canDeliver: boolean;
};

/**
 * Two-gate action surface for a shipment (CostingActions mirror) — the
 * dispatch/deliver asymmetry made visible (R-SHP-3 semantics):
 * - Draft → Dispatch is THE decision: a confirm panel (alertdialog, dialogKeys
 *   claim/release, Escape unwinds, focus restores to the trigger), gated
 *   shp.shipment.dispatch, with the maker-checker banner branch — the creator
 *   cannot dispatch their own shipment when the tenant flag is on.
 * - Dispatched → Confirm delivery is operational: a plain button with a
 *   one-line hint ("the warehouse confirms receipt"), gated shp.shipment.edit,
 *   NO maker-checker branch anywhere.
 * Perms are computed independently in the page: a user holding edit but not
 * dispatch sees only what they hold. Without a perm the button renders disabled
 * with a title hint (ApproveButton pattern). The 409 SHP_SHIPMENT_REVISION_
 * CONFLICT gets the refresh banner with no revision refetch (R-FE-6: no
 * expectedRevision anywhere). Delivered (and unknown) rounds render no actions.
 */
export function ShipmentActions({ lang, dict, shipmentId, status, canDispatch, canDeliver }: ShipmentActionsProps) {
  const t = dict.shipment;
  const [dispatchState, setDispatchState] = useState<ShipmentActionState>({ status: "idle" });
  const [dispatchPending, startDispatch] = useTransition();
  const [deliverState, setDeliverState] = useState<ShipmentActionState>({ status: "idle" });
  const [deliverPending, startDeliver] = useTransition();
  // "none" | which overlay is open; only the dispatch confirm panel is one.
  const [open, setOpen] = useState<"none" | "dispatch">("none");
  const dispatchTriggerRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  // The trigger and the panel are mutually exclusive branches, so the ref is
  // null while a panel is open; restore focus in an effect after the Cancel
  // commit remounts the trigger (a direct focus() call in the handler is dead).
  const restoreFocusRef = useRef(false);
  useEffect(() => {
    if (open === "none" && restoreFocusRef.current) {
      restoreFocusRef.current = false;
      dispatchTriggerRef.current?.focus();
    }
  }, [open]);
  const titleId = useId();
  const bodyId = useId();
  // Snapshot of the action state taken when the panel opens: the panel's banner
  // only renders for state objects produced after this open, so an error from
  // a previous attempt cannot survive a cancel-reopen (ReleasePanel discipline).
  const [openedState, setOpenedState] = useState<ShipmentActionState | null>(null);
  const reloadHref = `/${lang}/shipment/${shipmentId}`;
  const cancel = useCallback(() => {
    restoreFocusRef.current = true;
    setOpen("none");
  }, []);
  // Alertdialog semantics: Escape closes the topmost overlay (restoring focus
  // to its trigger) and Tab cycles inside the panel. The listener sits on
  // document (not the panel's own onKeyDown) so it still fires when focus has
  // escaped the panel; isTopmost leaves a co-open drawer/tour in charge.
  useEffect(() => {
    if (open === "none") return;
    const overlay = claimOverlay();
    const onKey = (event: KeyboardEvent) => {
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
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
        return;
      }
      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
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

  const onDispatch = () =>
    startDispatch(async () => {
      setDispatchState({ status: "idle" });
      const result = await dispatchShipment(lang, shipmentId);
      // redirect() on success unwinds with its own sentinel — only failures land here.
      setDispatchState(result);
    });

  // Deliver is operational: no confirm panel — the plain button fires the
  // command directly (the asymmetry against dispatch is the point, R-SHP-3).
  const onDeliver = () =>
    startDeliver(async () => {
      setDeliverState({ status: "idle" });
      const result = await deliverShipment(lang, shipmentId);
      setDeliverState(result);
    });

  const isDraft = status === "Draft";
  const isDispatched = status === "Dispatched";

  // Conflict from either action: refresh banner (no revision refetch — R-FE-6).
  const conflict = [dispatchState, deliverState].find((s) => s.status === "conflict") ?? null;

  if (!isDraft && !isDispatched) return null;

  return (
    <section aria-label={t.actions.panel} className="rounded-lg border border-border bg-card p-6">
      {conflict && (
        <div role="alert" className="mb-4 flex flex-wrap items-center gap-3 rounded-lg bg-lightwarning p-4">
          <span aria-hidden="true" className="text-warning">
            <AlertIcon />
          </span>
          <p className="text-sm font-medium">{t.errors.conflict}</p>
          <Link
            href={reloadHref}
            className="ms-auto flex h-9 items-center rounded-lg border border-border bg-background px-3 text-sm font-medium transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {t.actions.refresh}
          </Link>
        </div>
      )}
      {open === "none" && dispatchState.status === "error" && dispatchState.message && (
        <div role="alert" className="mb-4 flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <p className="min-w-0 text-sm font-medium">{dispatchState.message}</p>
        </div>
      )}
      {deliverState.status === "error" && deliverState.message && (
        <div role="alert" className="mb-4 flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <p className="min-w-0 text-sm font-medium">{deliverState.message}</p>
        </div>
      )}
      <div className="flex flex-wrap items-center gap-3">
        {isDraft && open === "none" && (
          <div className="flex flex-col gap-1">
            <button
              type="button"
              ref={dispatchTriggerRef}
              onClick={() => {
                setOpenedState(dispatchState);
                setOpen("dispatch");
              }}
              disabled={!canDispatch}
              title={canDispatch ? undefined : t.actions.noPermHint}
              className={`${BTN} bg-primary text-primary-foreground transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-60`}
            >
              {t.actions.dispatch}
            </button>
            {!canDispatch && <p className="text-xs text-sidebar-foreground">{t.actions.noPermHint}</p>}
          </div>
        )}
        {isDraft && open === "dispatch" && (
          <div
            ref={panelRef}
            role="alertdialog"
            aria-labelledby={titleId}
            aria-describedby={bodyId}
            className="w-full rounded-lg border border-border bg-card p-4"
          >
            <div className="flex gap-3">
              <span aria-hidden="true" className="mt-0.5 text-warning">
                <AlertIcon />
              </span>
              <div className="min-w-0">
                <p id={titleId} className="text-sm font-medium">{t.actions.dispatchConfirm}</p>
                <p id={bodyId} className="mt-0.5 text-sm text-sidebar-foreground">{t.actions.dispatchBody}</p>
              </div>
            </div>
            {dispatchState.status === "error" && dispatchState.message && dispatchState !== openedState && (
              <div role="alert" className="mt-4 flex gap-3 rounded-lg bg-lighterror p-4">
                <span aria-hidden="true" className="mt-0.5 text-error">
                  <AlertIcon />
                </span>
                <p className="min-w-0 text-sm font-medium">{dispatchState.message}</p>
              </div>
            )}
            <div className="mt-4 flex items-center justify-end gap-2">
              <button type="button" autoFocus onClick={cancel} className={GHOST}>
                {t.form.cancel}
              </button>
              <button
                type="button"
                disabled={dispatchPending}
                onClick={onDispatch}
                className={`${BTN} bg-primary text-primary-foreground disabled:opacity-60`}
              >
                {dispatchPending ? t.actions.dispatching : t.actions.dispatch}
              </button>
            </div>
          </div>
        )}
        {isDispatched && (
          <div className="flex flex-col gap-1">
            <button
              type="button"
              onClick={onDeliver}
              disabled={!canDeliver || deliverPending}
              title={canDeliver ? undefined : t.actions.noPermHint}
              className={`${BTN} bg-primary text-primary-foreground transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-60`}
            >
              {deliverPending ? t.actions.delivering : t.actions.deliver}
            </button>
            {/* Operational one-liner, not a decision prompt — the read of the asymmetry. */}
            {canDeliver ? (
              <p className="text-xs text-sidebar-foreground">{t.actions.deliverHint}</p>
            ) : (
              <p className="text-xs text-sidebar-foreground">{t.actions.noPermHint}</p>
            )}
          </div>
        )}
      </div>
    </section>
  );
}
