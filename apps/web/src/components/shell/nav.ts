import type { ComponentType } from "react";
import { CostingIcon, DashboardIcon, FactoryIcon, HistoryIcon, IdCardIcon, LayersIcon, OrdersIcon, ProductionIcon, SamplingIcon, ShipmentIcon, ShirtIcon, UsersIcon } from "@/components/icons";
import type { Dict } from "@/lib/i18n/getDict";

/** One sidebar entry: path under /{lang}, its dict.nav label key, its icon component,
 * and the permission code that gates it (unset = visible to every signed-in user). */
export type NavEntry = {
  href: string;
  dictKey: Exclude<keyof Dict["nav"], "label">;
  icon: ComponentType;
  perm?: string;
};

/**
 * Sidebar nav registry — the single source of truth Sidebar consumes. Later
 * modules append their entries here at merge; routes are the planned paths so
 * a module's page landing only needs the registry row, no Sidebar edit.
 */
export const NAV: NavEntry[] = [
  { href: "/dashboard", dictKey: "dashboard", icon: DashboardIcon },
  { href: "/buyers", dictKey: "buyers", icon: UsersIcon },
  { href: "/styles", dictKey: "styles", icon: ShirtIcon },
  { href: "/orders", dictKey: "orders", icon: OrdersIcon },
  { href: "/costing", dictKey: "costing", icon: CostingIcon, perm: "cst.costing.read" },
  { href: "/sampling", dictKey: "sampling", icon: SamplingIcon, perm: "smp.round.read" },
  { href: "/production", dictKey: "production", icon: ProductionIcon, perm: "eng.order.read" },
  { href: "/shipment", dictKey: "shipment", icon: ShipmentIcon, perm: "shp.shipment.read" },
  { href: "/materials", dictKey: "materials", icon: LayersIcon, perm: "pdm.material.read" },
  { href: "/users", dictKey: "users", icon: IdCardIcon, perm: "iam.user.read" },
  { href: "/audit", dictKey: "audit", icon: HistoryIcon, perm: "audit.read" },
  { href: "/facilities", dictKey: "facilities", icon: FactoryIcon, perm: "org.read" },
];

/** The entries a user may see — nav gating is perm-driven, applied server-side. */
export function navFor(perms: string[]): NavEntry[] {
  return NAV.filter((entry) => !entry.perm || perms.includes(entry.perm));
}
