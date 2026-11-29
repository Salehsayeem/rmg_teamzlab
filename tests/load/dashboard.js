// Dashboard aggregates — the three reads the dashboard page fires per load
// (buyers pageSize=100, styles, customer-orders pageSize=100) as one batched
// burst; roadmap tier 10/50 VUs, budget p95 < 400 ms.
import http from 'k6/http';
import { sleep } from 'k6';
import { Counter, Rate } from 'k6/metrics';
import { authHeaders, BASE_URL } from './lib.js';

const errors = new Rate('errors');
const rateLimited = new Counter('rate_limited');

export const options = {
  scenarios: {
    dashboard: { executor: 'constant-vus', vus: Number(__ENV.LOAD_VUS || 10), duration: __ENV.LOAD_DURATION || '30s' },
  },
  thresholds: {
    'http_req_duration{name:dash-buyers}': ['p(95)<400'],
    'http_req_duration{name:dash-styles}': ['p(95)<400'],
    'http_req_duration{name:dash-orders}': ['p(95)<400'],
    'errors': ['rate<0.001'],
  },
};

export default function () {
  const h = authHeaders();
  const responses = http.batch([
    ['GET', `${BASE_URL}/api/v1/ord/buyers?pageSize=100`, null, { headers: h, tags: { name: 'dash-buyers' } }],
    ['GET', `${BASE_URL}/api/v1/pdm/styles`, null, { headers: h, tags: { name: 'dash-styles' } }],
    ['GET', `${BASE_URL}/api/v1/ord/customer-orders?pageSize=100`, null, { headers: h, tags: { name: 'dash-orders' } }],
  ]);
  for (const res of responses) {
    if (res.status === 429) rateLimited.add(1); // global bucket shedding above per-user budget — by design
    else if (res.status !== 200) errors.add(true);
  }
  sleep(1);
}
