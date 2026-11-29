#!/usr/bin/env bash
# Wave 4 load baseline (roadmap): boot API + Workers (Release build) on a
# dedicated scratch DB (rmg_load), seed a moderate dataset, run the k6 scenario
# tiers from tests/load/, then measure the 10k outbox backlog drain. Never
# touches the dev DB (rmg_teamzlab) — same RMG_ENV_FILE isolation as smoke.sh.
# API on :5201 (LOAD_API_URL overrides); do not run concurrently with smoke/E2E
# scratch runs. ASPNETCORE_ENVIRONMENT stays Development because seed-on-boot is
# Development-gated; the Release build is the load-relevant part.
# Results land in tests/load/results/<ts>/ (gitignored); pass/fail per the
# roadmap budget table is printed at the end (k6 exit code carries thresholds).
set -u
cd "$(dirname "$0")/.." || exit 1
REPO="$(pwd)"
K6="$(command -v k6 || echo /c/Program\ Files/k6/k6.exe)"
API_URL="${LOAD_API_URL:-http://localhost:5201}"
API_PORT="$(printf '%s' "$API_URL" | sed -E 's|.*:([0-9]+).*|\1|')"
DURATION="${LOAD_DURATION:-30s}"
DB="rmg_load"
RESULTS="$REPO/tests/load/results/$(date +%Y%m%d-%H%M%S)"
SEED_ROWS=10000
DRAIN_CAP="${LOAD_DRAIN_CAP:-360}"   # seconds; past this we report measured drain rate + projection

PSQL="psql"
for v in 18 17 16; do
  [ -x "/c/Program Files/PostgreSQL/$v/bin/psql.exe" ] && PSQL="/c/Program Files/PostgreSQL/$v/bin/psql.exe" && break
done

envval() { sed -nE "s/^$1=([^;]*)\$/\1/p" "$REPO/.env" 2>/dev/null | head -1; }

DBHOST=$(envval 'ConnectionStrings__Default.*Host' ); DBHOST=${DBHOST:-localhost}
DBPORT=$(envval 'ConnectionStrings__Default.*Port'); DBPORT=${DBPORT:-5432}
DBUSER=$(envval 'ConnectionStrings__Default.*Username'); DBUSER=${DBUSER:-postgres}
DBPASS=$(envval 'ConnectionStrings__Default.*Password')
JWTKEY=$(envval 'Jwt__Key'); JWTKEY=${JWTKEY:-dev-only-secret-key-change-me-32chars-min!}
SEEDPW=$(envval 'Seed__AdminPassword'); SEEDPW=${SEEDPW:-Admin#12345}
CS="Host=$DBHOST;Port=$DBPORT;Database=$DB;Username=$DBUSER;Password=$DBPASS"

PG() { PGPASSWORD="$DBPASS" "$PSQL" -h "$DBHOST" -p "$DBPORT" -U "$DBUSER" -d "$1" -t -v ON_ERROR_STOP=1 -c "$2"; }

TMPENV=""
API_PID=""
WORKERS_PID=""
cleanup() {
  [ -n "$API_PID" ] && taskkill //PID "$API_PID" //T //F >/dev/null 2>&1
  [ -n "$WORKERS_PID" ] && taskkill //PID "$WORKERS_PID" //T //F >/dev/null 2>&1
  PG postgres "DROP DATABASE IF EXISTS $DB WITH (FORCE)" >/dev/null 2>&1
  [ -n "$TMPENV" ] && { rm -rf "$TMPENV" 2>/dev/null || { sleep 2; rm -rf "$TMPENV" 2>/dev/null || true; }; }
}
trap cleanup EXIT

mkdir -p "$RESULTS"

echo "== build (Release) =="
{ dotnet build src/Api -c Release && dotnet build src/Workers -c Release; } > "$RESULTS/build.log" 2>&1 \
  || { tail -25 "$RESULTS/build.log"; echo "FAIL: build"; exit 1; }

echo "== boot: scratch DB $DB + API $API_URL + Workers =="
curl -s -o /dev/null --max-time 2 "$API_URL/" && { echo "FAIL: $API_URL already in use — free it or set LOAD_API_URL"; exit 1; }

TMPENV="$(mktemp -d)"
printf 'ConnectionStrings__Default=%s\nJwt__Key=%s\nSeed__AdminPassword=%s\n' "$CS" "$JWTKEY" "$SEEDPW" > "$TMPENV/.env"

PG postgres "DROP DATABASE IF EXISTS $DB WITH (FORCE)" >/dev/null || exit 1
ConnectionStrings__Default="$CS" dotnet ef database update --project src/Database --context RmgDbContext >/dev/null || { echo "FAIL: migrate"; exit 1; }

cd "$TMPENV"
RMG_ENV_FILE="$TMPENV/.env" ASPNETCORE_ENVIRONMENT=Development \
  dotnet run --project "$REPO/src/Api" -c Release --no-build --no-launch-profile --urls "$API_URL" \
  > "$RESULTS/api.log" 2>&1 &
RMG_ENV_FILE="$TMPENV/.env" dotnet run --project "$REPO/src/Workers" -c Release --no-build --no-launch-profile \
  --load-marker rmg_load > "$RESULTS/workers.log" 2>&1 &
cd "$REPO"

for i in $(seq 1 120); do curl -s -o /dev/null --max-time 2 "$API_URL/" && break; sleep 1; [ "$i" = 120 ] && { echo "FAIL: API never became ready"; exit 1; }; done
API_PID=$(netstat -ano | grep ":$API_PORT" | grep LISTENING | head -1 | awk '{print $NF}')
WORKERS_PID=$(powershell -NoProfile -Command "(Get-CimInstance Win32_Process -Filter \"Name='Workers.exe'\" | Where-Object { \$_.CommandLine -match 'load-marker' } | Select-Object -First 1).ProcessId" | tr -d '\r')
echo "== API ready (PID $API_PID), Workers PID $WORKERS_PID =="

# ── dataset: full pageSize=100 pages + the capture/confirm fixtures ──────
echo "== seed dataset (100 buyers, 100 orders, fixtures) =="
TOKEN=$(curl -s -X POST "$API_URL/api/v1/auth/login" -H 'Content-Type: application/json' \
  -d '{"email":"admin@tzl.demo","password":"'"$SEEDPW"'"}' | sed -nE 's/.*"accessToken":"([^"]+)".*/\1/p')
[ -n "$TOKEN" ] || { echo "FAIL: seed login"; exit 1; }
AH="Authorization: Bearer $TOKEN"
CT="Content-Type: application/json"
BUYER_ID=$(curl -s -X POST "$API_URL/api/v1/ord/buyers" -H "$AH" -H "$CT" \
  -d '{"code":"LOAD-FIX-BUYER","name":"Load Fixture Buyer","country":"BD","currency":"USD"}' \
  | grep -oE '"id":"[0-9a-f-]{36}"' | head -1 | cut -d'"' -f4)
STYLE_RES=$(curl -s -X POST "$API_URL/api/v1/pdm/styles" -H "$AH" -H "$CT" \
  -d '{"code":"LOAD-FIX-STYLE","name":"Load Fixture Shirt","buyerId":"'"$BUYER_ID"'","variants":[{"colorCode":"NAVY","sizeCode":"M"}]}')
STYLE_ID=$(printf '%s' "$STYLE_RES" | grep -oE '"id":"[0-9a-f-]{36}"' | head -1 | cut -d'"' -f4)
VERSION_ID=$(printf '%s' "$STYLE_RES" | grep -oE '"versions":\[\{"id":"[0-9a-f-]{36}"' | grep -oE '[0-9a-f-]{36}')
curl -s -o /dev/null -X POST "$API_URL/api/v1/pdm/styles/$STYLE_ID/approve" -H "$AH"
for i in $(seq -w 1 100); do
  curl -s -o /dev/null -X POST "$API_URL/api/v1/ord/buyers" -H "$AH" -H "$CT" \
    -d '{"code":"LOAD-BUY-'"$i"'","name":"Load Buyer '"$i"'","country":"BD","currency":"USD"}'
  curl -s -o /dev/null -X POST "$API_URL/api/v1/ord/customer-orders" -H "$AH" -H "$CT" \
    -d '{"code":"LOAD-ORD-'"$i"'","buyerId":"'"$BUYER_ID"'","buyerPo":"LOAD-PO-'"$i"'","currency":"USD","orderDate":"2026-12-15","lines":[{"styleVersionId":"'"$VERSION_ID"'","price":4.5,"sizes":[{"colorCode":"NAVY","sizeCode":"M","qty":50}]}]}'
done

# ── k6 tiers: scenario:tier1,tier2… (budgets live in each script's thresholds) ──
echo "== k6 scenarios =="
# LOAD_MATRIX / LOAD_SKIP_DRAIN let callers run subsets (foreground chunking under shell caps).
MATRIX="${LOAD_MATRIX:-login:10,50,100 lists:10,50,100 orders:10,50 dashboard:10,50}"
RESULTS_TABLE=""
for entry in $MATRIX; do
  scenario="${entry%%:*}"; tiers="$(printf '%s' "${entry#*:}" | tr ',' ' ')"
  for vus in $tiers; do
    echo "-- $scenario @ ${vus} VUs (${DURATION})"
    LOAD_API_URL="$API_URL" LOAD_VUS="$vus" LOAD_DURATION="$DURATION" LOAD_PASSWORD="$SEEDPW" \
      LOAD_TOKEN="$TOKEN" \
      "$K6" run --summary-export "$RESULTS/$scenario-$vus.json" "$REPO/tests/load/$scenario.js" \
      > "$RESULTS/$scenario-$vus.log" 2>&1
    rc=$?
    [ $rc -eq 0 ] && verdict=PASS || verdict=FAIL
    RESULTS_TABLE="$RESULTS_TABLE$verdict  $scenario @ ${vus} VUs (k6 rc=$rc)\n"
  done
done

# ── outbox drain: 10k due Pending rows against the already-running Workers ──
if [ "${LOAD_SKIP_DRAIN:-0}" = "1" ]; then
  echo "== outbox drain: skipped (LOAD_SKIP_DRAIN) =="
else
echo "== outbox drain: seeding $SEED_ROWS-row backlog =="
PG "$DB" "INSERT INTO outbox_message (id,event_type,schema_version,tenant_id,aggregate_id,actor,correlation_id,occurred_at_utc,recorded_at_utc,payload,status,attempts,next_attempt_at_utc)
 SELECT gen_random_uuid(),'load.backlog',1,(SELECT id FROM tenant LIMIT 1),gen_random_uuid(),'load-seed','load',now(),now(),'{\"kind\":\"load\"}','Pending',0,now() FROM generate_series(1,$SEED_ROWS);" >/dev/null
T0=$(date +%s)
ELAPSED=0; REMAINING=$SEED_ROWS
while [ "$ELAPSED" -lt "$DRAIN_CAP" ]; do
  sleep 5
  ELAPSED=$(( $(date +%s) - T0 ))
  REMAINING=$(PG "$DB" "SELECT count(*) FROM outbox_message WHERE status='Pending' AND event_type='load.backlog';" | tr -d ' \r\n')
  [ "$REMAINING" = "0" ] && break
done
if [ "$REMAINING" = "0" ]; then
  RESULTS_TABLE="$RESULTS_TABLE PASS  outbox drain $SEED_ROWS rows in ${ELAPSED}s (budget < 60s)\n"
else
  RATE=$(( (SEED_ROWS - REMAINING) / ELAPSED ))
  PROJ=$(( REMAINING / (RATE > 0 ? RATE : 1) ))
  RESULTS_TABLE="$RESULTS_TABLE FAIL  outbox drain: $((SEED_ROWS - REMAINING))/$SEED_ROWS in ${ELAPSED}s (~${RATE} rows/s; projected remainder ${PROJ}s)\n"
fi
fi  # LOAD_SKIP_DRAIN

echo ""
echo "==================== baseline results ($RESULTS) ===================="
printf "$RESULTS_TABLE"
echo "====================================================================="
