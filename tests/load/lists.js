// Paginated lists — buyers + customer-orders at pageSize=100 (the API cap),
// roadmap tier 10/50/100 VUs, budget p95 < 300 ms per endpoint.
import http from 'k6/http';
import { sleep } from 'k6';
import { Counter, Rate } from 'k6/metrics';
import { authHeaders, BASE_URL } from './lib.js';

const errors = new Rate('errors');
// 429s from the global bucket are counted, not errored: single-user tiers above
// ~10 rps demand more than the per-user budget allows by design.
const rateLimited = new Counter('rate_limited');

export const options = {
  scenarios: {
    lists: { executor: 'constant-vus', vus: Number(__ENV.LOAD_VUS || 10), duration: __ENV.LOAD_DURATION || '30s' },
  },
  thresholds: {
    'http_req_duration{name:buyers}': ['p(95)<300'],
    'http_req_duration{name:orders}': ['p(95)<300'],
    'errors': ['rate<0.001'],
  },
};

export default function () {
  const h = authHeaders();
  for (const [tag, path] of [['buyers', '/ord/buyers?pageSize=100'], ['orders', '/ord/customer-orders?pageSize=100']]) {
    const res = http.get(`${BASE_URL}/api/v1${path}`, { headers: h, tags: { name: tag } });
    if (res.status === 429) rateLimited.add(1);
    else if (res.status !== 200) errors.add(true);
  }
  sleep(1);
}
