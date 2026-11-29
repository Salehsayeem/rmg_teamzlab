// Login burst — roadmap tier 10/50/100 VUs, budget p95 < 500 ms, errors < 0.1%.
// 429s are counted separately (`rate_limited`): from one load IP the seeded
// anonymous 10/min cap fires by design at 50/100 VUs, so `errors` counts only
// non-200/non-429 failures and p(95) is read on successful logins only.
import http from 'k6/http';
import { Counter, Rate } from 'k6/metrics';
import { BASE_URL, EMAIL, PASSWORD } from './lib.js';

const rateLimited = new Counter('rate_limited');

export const options = {
  scenarios: {
    burst: { executor: 'constant-vus', vus: Number(__ENV.LOAD_VUS || 10), duration: __ENV.LOAD_DURATION || '30s' },
  },
  thresholds: {
    'http_req_duration{name:login,expected_response:true}': ['p(95)<500'],
    'errors': ['rate<0.001'],
  },
};

const errors = new Rate('errors');

export default function () {
  const res = http.post(`${BASE_URL}/api/v1/auth/login`,
    JSON.stringify({ email: EMAIL, password: PASSWORD }),
    { headers: { 'Content-Type': 'application/json' }, tags: { name: 'login' } });
  if (res.status === 429) rateLimited.add(1);
  else if (res.status !== 200) errors.add(true);
}
