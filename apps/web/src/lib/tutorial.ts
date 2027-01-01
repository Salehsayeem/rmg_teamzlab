import type { Dict } from "@/lib/i18n/getDict";

/**
 * Structure of the tutorial (components/tutorial/TutorialModal); the words live in `dict.tour`.
 * The journey lists the app's end-to-end flow in the order work usually moves. `doPerm` is the
 * grant that lets a role perform a stage, `readPerm` the grant that lets it at least open the
 * screen — so what a visitor sees is decided by their own permissions, never by a role name.
 */
export type JourneyStep = {
  id: keyof Dict["tour"]["steps"];
  /** 1-based position in the flow; null for the introduction and the wrap-up. */
  number: number | null;
  /** Locale-neutral destination (`/…`); null where the step has no screen of its own. */
  href: string | null;
  readPerm?: string;
  doPerm?: string;
};

export const JOURNEY: readonly JourneyStep[] = [
  { id: "welcome", number: null, href: null },
  { id: "buyer", number: 1, href: "/buyers", readPerm: "ord.buyer.read", doPerm: "ord.buyer.create" },
  { id: "style", number: 2, href: "/styles", readPerm: "pdm.style.read", doPerm: "pdm.style.create" },
  { id: "bom", number: 3, href: "/styles", readPerm: "pdm.bom.read", doPerm: "pdm.bom.create" },
  { id: "approve", number: 4, href: "/styles", readPerm: "pdm.style.read", doPerm: "pdm.style.approve" },
  { id: "costing", number: 5, href: "/costing", readPerm: "cst.costing.read", doPerm: "cst.costing.create" },
  { id: "sampling", number: 6, href: "/sampling", readPerm: "smp.round.read", doPerm: "smp.round.create" },
  { id: "capture", number: 7, href: "/orders", readPerm: "ord.order.read", doPerm: "ord.order.create" },
  { id: "confirm", number: 8, href: "/orders", readPerm: "ord.order.read", doPerm: "ord.order.confirm" },
  { id: "production", number: 9, href: "/production", readPerm: "eng.order.read", doPerm: "eng.order.create" },
  { id: "shipment", number: 10, href: "/shipment", readPerm: "shp.shipment.read", doPerm: "shp.shipment.create" },
  { id: "done", number: null, href: null },
];

/** What the signed-in role may do with a step: perform it, only look at it, or nothing. */
export type StepAccess = "do" | "view" | "none";

export function stepAccess(perms: string[], step: JourneyStep): StepAccess {
  if (step.doPerm && perms.includes(step.doPerm)) return "do";
  // The introduction and the wrap-up belong to everyone.
  if (!step.readPerm || perms.includes(step.readPerm)) return step.doPerm ? "view" : "do";
  return "none";
}

export type CapabilityGroupId = keyof Dict["tour"]["groups"];

export type Capability = {
  id: keyof Dict["tour"]["capabilities"];
  perm: string;
  /** Screen the capability is exercised on; omitted where the grant has no screen of its own. */
  href?: string;
};

/** Everything a role can be granted, grouped the way the sidebar is. */
export const CAPABILITY_GROUPS: readonly { id: CapabilityGroupId; capabilities: readonly Capability[] }[] = [
  {
    id: "people",
    capabilities: [
      { id: "manageUsers", perm: "iam.user.manage", href: "/users" },
      { id: "seeUsers", perm: "iam.user.read", href: "/users" },
      { id: "workspaceSettings", perm: "org.settings.manage", href: "/account" },
      { id: "auditTrail", perm: "audit.read", href: "/audit" },
      { id: "facilities", perm: "org.read", href: "/facilities" },
    ],
  },
  {
    id: "product",
    capabilities: [
      { id: "createBuyers", perm: "ord.buyer.create", href: "/buyers/new" },
      { id: "editBuyers", perm: "ord.buyer.manage" },
      { id: "createStyles", perm: "pdm.style.create", href: "/styles/new" },
      { id: "editStyles", perm: "pdm.style.edit" },
      { id: "approveStyles", perm: "pdm.style.approve", href: "/styles" },
      { id: "createBoms", perm: "pdm.bom.create", href: "/styles" },
      { id: "releaseBoms", perm: "pdm.bom.approve", href: "/styles" },
      { id: "createMaterials", perm: "pdm.material.create", href: "/materials/new" },
      { id: "editMaterials", perm: "pdm.material.edit" },
    ],
  },
  {
    id: "commercial",
    capabilities: [
      { id: "createCosting", perm: "cst.costing.create", href: "/costing/new" },
      { id: "approveCosting", perm: "cst.costing.approve", href: "/costing" },
      { id: "createSampling", perm: "smp.round.create", href: "/sampling/new" },
      { id: "decideSampling", perm: "smp.round.approve", href: "/sampling" },
      { id: "createOrders", perm: "ord.order.create", href: "/orders/new" },
      { id: "confirmOrders", perm: "ord.order.confirm", href: "/orders" },
    ],
  },
  {
    id: "delivery",
    capabilities: [
      { id: "createProduction", perm: "eng.order.create", href: "/production/new" },
      { id: "releaseProduction", perm: "eng.order.release", href: "/production" },
      { id: "createShipments", perm: "shp.shipment.create", href: "/shipment/new" },
      { id: "dispatchShipments", perm: "shp.shipment.dispatch", href: "/shipment" },
    ],
  },
];

/** The capability ids a role holds, in catalogue order. */
export function capabilitiesFor(perms: string[]): Capability["id"][] {
  return CAPABILITY_GROUPS.flatMap((group) =>
    group.capabilities.filter((cap) => perms.includes(cap.perm)).map((cap) => cap.id),
  );
}
