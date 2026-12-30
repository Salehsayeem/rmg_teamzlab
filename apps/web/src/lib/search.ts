/**
 * Global search read models, mirroring GET /api/v1/search
 * (src/BuildingBlocks/Common/Search.cs) — camelCase as serialized. Types and pure helpers
 * only, so server components and vitest can both import it.
 */

export type SearchHitDto = { id: string; status: string | null; code: string; title: string };
export type SearchGroupDto = { kind: string; hits: SearchHitDto[] };
export type SearchResultsDto = { query: string; groups: SearchGroupDto[] };

/** Wire kinds in the order the API returns them (module registration order). */
export const SEARCH_KINDS = [
  "facilities",
  "users",
  "buyers",
  "orders",
  "styles",
  "materials",
  "costing",
  "sampling",
  "production",
  "shipment",
] as const;
export type SearchKind = (typeof SEARCH_KINDS)[number];

export const MIN_QUERY_LENGTH = 2;
export const MAX_QUERY_LENGTH = 100;

// Where a hit opens: the detail route where one exists. Users and materials have no detail
// page, so they land on the list and the edit screen respectively.
const HREF: Record<SearchKind, (id: string) => string> = {
  facilities: (id) => `/facilities/${id}`,
  users: () => "/users",
  buyers: (id) => `/buyers/${id}`,
  orders: (id) => `/orders/${id}`,
  styles: (id) => `/styles/${id}`,
  materials: (id) => `/materials/${id}/edit`,
  costing: (id) => `/costing/${id}`,
  sampling: (id) => `/sampling/${id}`,
  production: (id) => `/production/${id}`,
  shipment: (id) => `/shipment/${id}`,
};

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** Locale-neutral destination of a hit (`/…`); the page prefixes `/{lang}`. Null for a kind or
 * id this app cannot route, which renders as plain text rather than a broken link. */
export function kindHref(kind: string, id: string): string | null {
  const build = (HREF as Record<string, ((id: string) => string) | undefined>)[kind];
  if (!build) return null;
  // Kinds with no per-record route ignore the id; the rest only ever link a well-formed id.
  if (kind !== "users" && !UUID.test(id)) return null;
  return build(id);
}

/** Label key for a kind, or null when the API sent a kind this app does not know. */
export function kindLabelKey(kind: string): SearchKind | null {
  return (SEARCH_KINDS as readonly string[]).includes(kind) ? (kind as SearchKind) : null;
}
