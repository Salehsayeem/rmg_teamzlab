# Load baseline (roadmap Wave 4) — 2026-11-29

Harness: `tests/load/*.js` (k6) + `scripts/load.sh` — boots the API + Workers (Release) on a
scratch DB (`rmg_load`, `RMG_ENV_FILE`-isolated; the dev DB is never touched), seeds 100 buyers /
100 orders, runs the tier matrix, then measures a 10k-row outbox backlog drain. k6 exit codes
carry the budget thresholds; raw k6 exports land in `tests/load/results/` (gitignored).
`LOAD_MATRIX` / `LOAD_SKIP_DRAIN` let callers run subsets (used for foreground chunking).

Baseline measured at pin `a38cc7b` (pre-hardening); re-measure at `bb79db0` (post Wave-3 items
3/4/5: global rate-limit bucket, outbox SKIP LOCKED + continuous drain, claim TTL sweeper).

## Budgets vs measured (p95 of served requests)

| Scenario | Tier (VUs) | Budget | Baseline `a38cc7b` | Post-hardening `bb79db0` |
|---|---|---|---|---|
| Login burst | 10/50/100 | p95 < 500 ms | 261/294/0 ms (served; 10/min per-IP cap sheds the rest) | 258/184/0 ms (unchanged — anonymous partition kept by design) |
| Lists (buyers, orders @ pageSize=100) | 10 | p95 < 300 ms | 39/58 ms | 19/19 ms |
| Lists | 50 | p95 < 300 ms | 8/11 ms | 21/17 ms (+2,451 429s shed) |
| Lists | 100 | p95 < 300 ms | 44/59 ms | 34/14 ms (+5,683 429s shed) |
| Order capture → confirm | 10 | p95 < 500 ms, zero double-confirms | 59/49 ms | 19/22 ms |
| Order capture → confirm | 50 | p95 < 500 ms | 30/23 ms | 5/31 ms (+389,314 429s shed) |
| Dashboard aggregates | 10/50 | p95 < 400 ms | 13-16 / 28-37 ms | 13-14 / 9-12 ms |
| Outbox drain (10k backlog) | — | < 60 s | **FAIL** — 1,554/10,000 in 364 s (~4 rows/s; ~35 min projected) | **PASS** — 10,000 in **5 s** |

## Findings

1. **Outbox drain was the real gap** (Wave-3 item 4): the old 5s poll delay between 50-row batches
   projected ~35 min for a 10k backlog. Continuous drain on full batches + `SKIP LOCKED` claims
   clears it in 5s — the regression bar for future changes is now 60s.
2. **Latency budgets pass everywhere with order-of-magnitude headroom**, before and after the
   hardening; the global bucket added no measurable per-request cost (10-VU tiers, where nothing
   sheds, are equal or faster post-hardening).
3. **The global rate-limit bucket sheds, it doesn't slow down** (Wave-3 item 3): single-user tiers
   above ~10 rps (50/100 VUs) get 429 `RATE_LIMITED` for the excess — served requests keep
   microsecond-to-millisecond p95s. The k6 scenarios count 429s in a separate `rate_limited`
   metric; `errors` stays a true-failure metric. The 50/100-VU single-user tiers measure policy,
   not capacity.
4. **Login burst from one IP is capped at 10/min by design** (anonymous partition preserved from
   the pre-hardening per-endpoint policy) — the login budget is only assessable on the handful of
   served requests; multi-IP production behavior differs.

Re-run: `LOAD_API_URL=http://localhost:5301 bash scripts/load.sh` (whole matrix, ~15 min) or in
foreground chunks via `LOAD_MATRIX`/`LOAD_SKIP_DRAIN`.
