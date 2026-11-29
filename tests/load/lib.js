// Shared k6 config + per-VU login cache. Scenarios read the target from LOAD_* env
// (load.sh sets them); defaults match scripts/load.sh's scratch boot.
import http from 'k6/http';

export const BASE_URL = __ENV.LOAD_API_URL || 'http://localhost:5201';
export const EMAIL = __ENV.LOAD_EMAIL || 'admin@tzl.demo';
export const PASSWORD = __ENV.LOAD_PASSWORD || 'Admin#12345';

const AUTH_URL = `${BASE_URL}/api/v1/auth/login`;
const tokens = {};

// load.sh logs in once and passes the JWT down (LOAD_TOKEN): from one load IP
// the anonymous 10/min login cap would otherwise exhaust across scenarios.
export function loginToken() {
  if (__ENV.LOAD_TOKEN) return __ENV.LOAD_TOKEN;
  if (tokens[__VU]) return tokens[__VU];
  const res = http.post(AUTH_URL, JSON.stringify({ email: EMAIL, password: PASSWORD }),
    { headers: { 'Content-Type': 'application/json' }, tags: { name: 'setup-login' } });
  if (res.status !== 200) throw new Error(`setup login failed: ${res.status} ${res.body}`);
  tokens[__VU] = res.json().data.accessToken;
  return tokens[__VU];
}

export function authHeaders() {
  return { Authorization: `Bearer ${loginToken()}`, 'Content-Type': 'application/json' };
}
