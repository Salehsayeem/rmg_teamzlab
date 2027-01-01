/** Canonical 8-4-4-4-12 hex id. Route ids and server-action arguments are checked with
 *  it before they are interpolated into an API path — a caller can send any string. */
const GUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function isGuid(value: string): boolean {
  return GUID_PATTERN.test(value);
}
