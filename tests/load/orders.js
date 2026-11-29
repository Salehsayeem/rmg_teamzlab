// Order capture → confirm (the [Idempotent] confirm path) — roadmap tier 10/50 VUs,
// budget p95 < 500 ms, zero double-confirms. Each iteration creates its own order
// (unique code) and confirms exactly once with a unique Idempotency-Key; k6 never
// retries, so a "double confirm" could only come from the server — visible as a
// non-200 confirm.
import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Rate } from 'k6/metrics';
import { authHeaders, BASE_URL } from './lib.js';

const errors = new Rate('errors');
const rateLimited = new Counter('rate_limited');

export const options = {
  scenarios: {
    capture: { executor: 'constant-vus', vus: Number(__ENV.LOAD_VUS || 10), duration: __ENV.LOAD_DURATION || '30s' },
  },
  thresholds: {
    'http_req_duration{name:capture}': ['p(95)<500'],
    'http_req_duration{name:confirm}': ['p(95)<500'],
    'errors': ['rate<0.001'],
  },
};

export function setup() {
  const h = authHeaders();
  // Timestamped fixture codes: multiple tiers run this setup against the same
  // scratch DB, and codes are tenant-unique (a plain 422 on reuse kills setup).
  const n = Date.now();
  const buyer = http.post(`${BASE_URL}/api/v1/ord/buyers`,
    JSON.stringify({ code: `LOAD-BUY-S${n}`, name: 'Load Buyer', country: 'BD', currency: 'USD' }),
    { headers: h, tags: { name: 'setup' } });
  const style = http.post(`${BASE_URL}/api/v1/pdm/styles`,
    JSON.stringify({ code: `LOAD-STY-S${n}`, name: 'Load Shirt', buyerId: buyer.json().data.id,
      variants: [{ colorCode: 'NAVY', sizeCode: 'M' }] }),
    { headers: h, tags: { name: 'setup' } });
  http.post(`${BASE_URL}/api/v1/pdm/styles/${style.json().data.id}/approve`, '', { headers: h, tags: { name: 'setup' } });
  return { versionId: style.json().data.versions[0].id, buyerId: buyer.json().data.id };
}

export default function (data) {
  const h = authHeaders();
  const n = `${__VU}-${__ITER}`;
  const capture = http.post(`${BASE_URL}/api/v1/ord/customer-orders`,
    JSON.stringify({ code: `LOAD-ORD-${n}`, buyerId: data.buyerId, buyerPo: `LOAD-PO-${n}`,
      currency: 'USD', orderDate: '2026-12-15',
      lines: [{ styleVersionId: data.versionId, price: 4.5, sizes: [{ colorCode: 'NAVY', sizeCode: 'M', qty: 50 }] }] }),
    { headers: h, tags: { name: 'capture' } });
  if (capture.status === 429) { rateLimited.add(1); return; } // global bucket — no order created to confirm
  if (capture.status !== 201) { errors.add(true); return; }
  const orderId = capture.json().data.id;
  const confirm = http.post(`${BASE_URL}/api/v1/ord/customer-orders/${orderId}/confirm`,
    JSON.stringify({ expectedRevision: 1 }),
    { headers: { ...h, 'Idempotency-Key': `load-confirm-${n}` }, tags: { name: 'confirm' } });
  if (confirm.status === 429) rateLimited.add(1);
  else check(confirm, {
    'confirmed exactly once (200)': (r) => r.status === 200,
  }) || errors.add(true);
  sleep(1);
}
