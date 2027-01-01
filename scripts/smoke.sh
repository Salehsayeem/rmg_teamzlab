#!/usr/bin/env bash
# T23 smoke: boot the API on its own scratch DB (rmg_t23_scratch), curl every
# pilot endpoint, then tear everything down. Non-zero exit on any probe
# mismatch.
#
# Covered (authenticated with the admin token unless noted):
#   login; facilities; users; roles; uoms; materials (+update, stale 409);
#   buyers (+update, stale); styles (approve); boms (lines, update, release);
#   orders (+update, stale, confirm); costing (list, create with Material +
#   Labor lines, submit, approve, below-floor 422); sampling (+update, stale,
#   send, approve, reject with a reason); production (+update, stale, release);
#   shipment (+update, stale, dispatch, deliver); audit events (+entityType
#   filter). Negative probes expect 4xx. Onboarding (signup, ambiguous login) and
#   invites / verification / settings run in the anonymous block after the
#   rate-limit sleep.
#
# Scratch isolation: the API gets RMG_ENV_FILE pointing at a temp-dir .env.
# (cwd tricks don't work: dotnet run launches Web SDK apps with cwd = project
# dir, so the boot walk-up would find the checkout's own .env — env-var
# prefixes do NOT beat a loaded .env either.) Works from any checkout; the dev
# DB rmg_teamzlab is never touched. API on :5101 (SMOKE_API_URL overrides). Do
# not run concurrently with the E2E harness — both use rmg_t23_scratch.
set -u
cd "$(dirname "$0")/.." || exit 1
REPO="$(pwd)"
API_URL="${SMOKE_API_URL:-http://localhost:5101}"
API_PORT="$(printf '%s' "$API_URL" | sed -E 's|.*:([0-9]+).*|\1|')"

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
DB="rmg_t23_scratch"
CS="Host=$DBHOST;Port=$DBPORT;Database=$DB;Username=$DBUSER;Password=$DBPASS"

PG() { PGPASSWORD="$DBPASS" "$PSQL" -h "$DBHOST" -p "$DBPORT" -U "$DBUSER" -d "$1" -v ON_ERROR_STOP=1 -c "$2"; }

TMPENV=""
API_PID=""
cleanup() {
  [ -n "$API_PID" ] && taskkill //PID "$API_PID" //T //F >/dev/null 2>&1
  PG postgres "DROP DATABASE IF EXISTS $DB WITH (FORCE)" >/dev/null 2>&1
  # The API child holds cwd inside TMPENV; the lock releases a beat after the kill.
  [ -n "$TMPENV" ] && { rm -rf "$TMPENV" 2>/dev/null || { sleep 2; rm -rf "$TMPENV" 2>/dev/null || true; }; }
}
trap cleanup EXIT

PASS=0; FAIL=0
probe() { # probe NAME WANT_STATUS METHOD API_V1_PATH [BODY] [TOKEN]
  local name="$1" want="$2" method="$3" path="$4" body="${5:-}" token="${6:-}"
  local args=(-o "$TMPENV/out" -w '%{http_code}' -X "$method" "$API_URL/api/v1$path")
  [ -n "$token" ] && args+=(-H "Authorization: Bearer $token")
  [ -n "$body" ] && args+=(-H "Content-Type: application/json" -d "$body")
  local got; got=$(curl -s "${args[@]}")
  if [ "$got" = "$want" ]; then
    echo "PASS  $name"; PASS=$((PASS+1)); return 0
  fi
  echo "FAIL  $name  ($method $path -> $got, want $want)"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); return 1
}

first_id() { grep -oE '"id":"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}"' | head -1 | cut -d'"' -f4; }
version_id() { grep -oE '"versions":\[\{"id":"[0-9a-f-]{36}"' | head -1 | grep -oE '[0-9a-f-]{36}'; }

TMPENV="$(mktemp -d)" || exit 1

echo "== boot: scratch DB $DB + API on $API_URL =="
# Owner rule (2026-12-15): a busy port floats to the next free one (the
# concurrency warning above still stands — both harnesses share the scratch DB).
# netstat, not curl: a silent port-holder (no HTTP reply) would look free to curl.
while netstat -ano | grep LISTENING | grep -q ":$API_PORT "; do
  API_PORT=$((API_PORT + 1))
  API_URL="http://localhost:$API_PORT"
done
echo "smoke API on :$API_PORT"

# The scratch .env is passed explicitly via RMG_ENV_FILE — see the header note
# on why cwd-based isolation is unreliable under dotnet run.
printf 'ConnectionStrings__Default=%s\nJwt__Key=%s\nSeed__AdminPassword=%s\n' "$CS" "$JWTKEY" "$SEEDPW" > "$TMPENV/.env"

# Scratch drop retries: a just-killed server's connections can hold the DB briefly (db retry).
for _attempt in 1 2 3; do
  PG postgres "DROP DATABASE IF EXISTS $DB WITH (FORCE)" >/dev/null 2>&1 && break
  [ "$_attempt" = 3 ] && { echo "FAIL: cannot drop scratch DB after 3 attempts"; exit 1; }
  sleep 2
done
ConnectionStrings__Default="$CS" dotnet ef database update --project src/Database --context RmgDbContext >/dev/null || { echo "FAIL: migrate"; exit 1; }

cd "$TMPENV"
RMG_ENV_FILE="$TMPENV/.env" ASPNETCORE_ENVIRONMENT=Development dotnet run --project "$REPO/src/Api" --no-launch-profile --urls "$API_URL" >/dev/null 2>&1 &
API_PID=$!
cd "$REPO"

for i in $(seq 1 120); do curl -s -o /dev/null --max-time 2 "$API_URL/" && break; sleep 1; [ "$i" = 120 ] && { echo "FAIL: API never became ready"; exit 1; }; done
echo "== API ready =="

# Resolve the API's Windows PID from the listening port (MSYS $! is not a
# Windows PID, so taskkill //T would miss the tree).
API_PID=$(netstat -ano | grep ":$API_PORT" | grep LISTENING | head -1 | awk '{print $NF}')

echo "== probes =="
probe "login"               200 POST /auth/login '{"email":"admin@tzl.demo","password":"'"$SEEDPW"'"}'
TOKEN=$(sed -nE 's/.*"accessToken":"([^"]+)".*/\1/p' "$TMPENV/out")
[ -n "$TOKEN" ] || { echo "FAIL: no token from login"; exit 1; }

probe "facilities"          200 GET /org/facilities "" "$TOKEN"
probe "users"               200 GET /iam/users "" "$TOKEN"
probe "roles"               200 GET /iam/roles "" "$TOKEN"
probe "uoms"                200 GET /pdm/uoms "" "$TOKEN"
probe "materials list"      200 GET /pdm/materials "" "$TOKEN"

probe "create material"     201 POST /pdm/materials '{"code":"SMOKE-RM-01","name":"Smoke fabric","category":"Fabric","baseUomCode":"KG"}' "$TOKEN"
MATERIAL_ID=$(first_id < "$TMPENV/out")

probe "update material"       200 PUT "/pdm/materials/$MATERIAL_ID" '{"name":"Smoke Fabric Updated","category":"Fabric","baseUomCode":"PC","expectedRevision":1}' "$TOKEN"
probe "update material stale" 409 PUT "/pdm/materials/$MATERIAL_ID" '{"name":"X","baseUomCode":"PC","expectedRevision":99}' "$TOKEN"

probe "create buyer"        201 POST /ord/buyers '{"code":"SMOKE-BUY-01","name":"Smoke Buyer Ltd","country":"BD","currency":"USD"}' "$TOKEN"
BUYER_ID=$(first_id < "$TMPENV/out")

probe "update buyer"        200 PUT "/ord/buyers/$BUYER_ID" '{"name":"Smoke Buyer Updated","country":"BD","currency":"USD","contacts":[],"expectedRevision":1}' "$TOKEN"
probe "update buyer stale"  409 PUT "/ord/buyers/$BUYER_ID" '{"name":"X","country":"BD","currency":"USD","expectedRevision":99}' "$TOKEN"

probe "create style"        201 POST /pdm/styles '{"code":"SMOKE-STY-01","name":"Smoke Shirt","buyerId":"'"$BUYER_ID"'","variants":[{"colorCode":"NAVY","sizeCode":"M"}]}' "$TOKEN"
STYLE_ID=$(first_id < "$TMPENV/out"); VERSION_ID=$(version_id < "$TMPENV/out")

probe "update style"        200 PUT "/pdm/styles/$STYLE_ID" '{"name":"Smoke Shirt Updated","buyerId":"'"$BUYER_ID"'","expectedRevision":1}' "$TOKEN"
probe "update style stale"  409 PUT "/pdm/styles/$STYLE_ID" '{"name":"X","buyerId":"'"$BUYER_ID"'","expectedRevision":99}' "$TOKEN"

probe "approve style"       200 POST "/pdm/styles/$STYLE_ID/approve" "" "$TOKEN"
probe "create bom"          201 POST /pdm/boms '{"styleVersionId":"'"$VERSION_ID"'"}' "$TOKEN"
BOM_ID=$(first_id < "$TMPENV/out")
probe "add bom line"        201 POST "/pdm/boms/$BOM_ID/lines" '{"materialId":"'"$MATERIAL_ID"'","qtyPerUnit":1.2,"uomCode":"KG","wastePct":5}' "$TOKEN"
LINE_ID=$(first_id < "$TMPENV/out")
probe "update bom line"     200 PUT "/pdm/boms/$BOM_ID/lines/$LINE_ID" '{"materialId":"'"$MATERIAL_ID"'","qtyPerUnit":2.5,"uomCode":"PC","wastePct":0,"expectedRevision":1}' "$TOKEN"
probe "release bom"         200 POST "/pdm/boms/$BOM_ID/approve" "" "$TOKEN"

probe "create order"        201 POST /ord/customer-orders '{"code":"SMOKE-ORD-01","buyerId":"'"$BUYER_ID"'","buyerPo":"SMOKE-PO-01","currency":"USD","orderDate":"2026-12-15","lines":[{"styleVersionId":"'"$VERSION_ID"'","price":4.5,"sizes":[{"colorCode":"NAVY","sizeCode":"M","qty":50}]}]}' "$TOKEN"
ORDER_ID=$(first_id < "$TMPENV/out")
probe "update order"        200 PUT "/ord/customer-orders/$ORDER_ID" '{"buyerId":"'"$BUYER_ID"'","buyerPo":"SMOKE-PO-02","currency":"USD","orderDate":"2026-12-15","lines":[{"styleVersionId":"'"$VERSION_ID"'","price":5.5,"sizes":[{"colorCode":"NAVY","sizeCode":"M","qty":60}]}],"expectedRevision":1}' "$TOKEN"
probe "update order stale"  409 PUT "/ord/customer-orders/$ORDER_ID" '{"buyerId":"'"$BUYER_ID"'","buyerPo":"SMOKE-PO-03","currency":"USD","orderDate":"2026-12-15","lines":[],"expectedRevision":99}' "$TOKEN"
probe "confirm order"       200 POST "/ord/customer-orders/$ORDER_ID/confirm" '{"expectedRevision":2}' "$TOKEN"

# Costing (R-CST-5): 0.35 kg × 4.50 + 12.5 SAM × 0.12 = 3.075 direct; 8% overhead and
# 5% commission take the total to 3.47475 against a 6.50 quote. Submit bumps the
# revision to 2 — the expectedRevision approve must carry.
# COST_LINES is the inside of the lines array: each request wraps it in [ ].
COST_LINES='{"costHead":"Material","materialId":"'"$MATERIAL_ID"'","description":null,"samMinutes":null,"qty":0.35,"uomCode":"KG","rate":4.5},{"costHead":"Labor","materialId":null,"description":"Sewing SAM","samMinutes":12.5,"qty":null,"uomCode":null,"rate":0.12}'
probe "costing list"        200 GET /cst/cost-sheets "" "$TOKEN"
probe "create cost sheet"   201 POST /cst/cost-sheets '{"code":"SMOKE-CST-01","styleVersionId":"'"$VERSION_ID"'","currency":"USD","quotedPrice":6.5,"overheadPct":8,"commissionPct":5,"lines":['"$COST_LINES"']}' "$TOKEN"
CST_ID=$(first_id < "$TMPENV/out")
if grep -q '"status":"Draft"' "$TMPENV/out" && grep -q '"totalCost":3.47475' "$TMPENV/out"; then echo "PASS  cost sheet totals body"; PASS=$((PASS+1)); else echo "FAIL  cost sheet totals body"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi
probe "submit cost sheet"   200 POST "/cst/cost-sheets/$CST_ID/submit" "" "$TOKEN"
probe "approve cost sheet"  200 POST "/cst/cost-sheets/$CST_ID/approve" '{"expectedRevision":2}' "$TOKEN"
if grep -q '"status":"Approved"' "$TMPENV/out"; then echo "PASS  cost sheet approved body"; PASS=$((PASS+1)); else echo "FAIL  cost sheet approved body"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi
# Below the floor: the same lines quoted at 1.00 (< total 3.47475) create and submit fine,
# but approve compares exact decimals and refuses.
probe "create cost sheet below floor" 201 POST /cst/cost-sheets '{"code":"SMOKE-CST-02","styleVersionId":"'"$VERSION_ID"'","currency":"USD","quotedPrice":1,"overheadPct":8,"commissionPct":5,"lines":['"$COST_LINES"']}' "$TOKEN"
CST2_ID=$(first_id < "$TMPENV/out")
probe "submit cost sheet below floor" 200 POST "/cst/cost-sheets/$CST2_ID/submit" "" "$TOKEN"
probe "approve below floor"           422 POST "/cst/cost-sheets/$CST2_ID/approve" '{"expectedRevision":2}' "$TOKEN"
if grep -q '"code":"QUOTE_BELOW_FLOOR"' "$TMPENV/out"; then echo "PASS  quote below floor code"; PASS=$((PASS+1)); else echo "FAIL  quote below floor code"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi

# Decisions (maker-checker is off in the seed, so the admin may decide what it prepared).
probe "create sampling round" 201 POST /smp/sampling-rounds '{"code":"SMOKE-SMP-01","styleVersionId":"'"$VERSION_ID"'","roundType":"Fit"}' "$TOKEN"
ROUND_ID=$(first_id < "$TMPENV/out")
probe "update sampling round"      200 PUT "/smp/sampling-rounds/$ROUND_ID" '{"styleVersionId":"'"$VERSION_ID"'","roundType":"Proto","expectedRevision":1}' "$TOKEN"
probe "update sampling round stale" 409 PUT "/smp/sampling-rounds/$ROUND_ID" '{"styleVersionId":"'"$VERSION_ID"'","roundType":"Fit","expectedRevision":99}' "$TOKEN"
probe "send sampling round"        200 POST "/smp/sampling-rounds/$ROUND_ID/send" "" "$TOKEN"
probe "approve sampling round"     200 POST "/smp/sampling-rounds/$ROUND_ID/approve" "" "$TOKEN"
# A second round walks the other branch: rejected with a reason.
probe "create sampling round to reject" 201 POST /smp/sampling-rounds '{"code":"SMOKE-SMP-02","styleVersionId":"'"$VERSION_ID"'","roundType":"Fit"}' "$TOKEN"
ROUND2_ID=$(first_id < "$TMPENV/out")
probe "send second sampling round"      200 POST "/smp/sampling-rounds/$ROUND2_ID/send" "" "$TOKEN"
probe "reject sampling round"           200 POST "/smp/sampling-rounds/$ROUND2_ID/reject" '{"reason":"Buyer asked for a redo."}' "$TOKEN"
if grep -q '"status":"Rejected"' "$TMPENV/out" && grep -q '"rejectReason":"Buyer asked for a redo."' "$TMPENV/out"; then echo "PASS  reject reason body"; PASS=$((PASS+1)); else echo "FAIL  reject reason body"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi

probe "create production order" 201 POST /eng/production-orders '{"code":"SMOKE-PRO-01","styleVersionId":"'"$VERSION_ID"'","plannedQty":500,"orderDate":"2026-12-15","dueDate":"2027-01-15"}' "$TOKEN"
PROD_ID=$(first_id < "$TMPENV/out")
probe "update production order"      200 PUT "/eng/production-orders/$PROD_ID" '{"styleVersionId":"'"$VERSION_ID"'","plannedQty":750,"orderDate":"2026-12-15","dueDate":"2027-01-15","expectedRevision":1}' "$TOKEN"
probe "update production order stale" 409 PUT "/eng/production-orders/$PROD_ID" '{"styleVersionId":"'"$VERSION_ID"'","plannedQty":800,"orderDate":"2026-12-15","dueDate":"2027-01-15","expectedRevision":99}' "$TOKEN"

# BOM snapshot (R-ENG-1): a Draft order previews its version's released BOM, the release captures it.
# Every probe below carries the token, so none draws on the anonymous bucket.
# The release is the decision probe as well: the order is released once, between the preview and
# the snapshot. A second release would answer 422 and turn the preview into a snapshot.
probe "production order bom (preview)" 200 GET "/eng/production-orders/$PROD_ID/bom" "" "$TOKEN"
if grep -q '"source":"Preview"' "$TMPENV/out" && grep -q '"materialCode":"SMOKE-RM-01"' "$TMPENV/out"; then echo "PASS  bom preview body"; PASS=$((PASS+1)); else echo "FAIL  bom preview body"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi
probe "release production order"      200 POST "/eng/production-orders/$PROD_ID/release" "" "$TOKEN"
probe "production order bom (snapshot)" 200 GET "/eng/production-orders/$PROD_ID/bom" "" "$TOKEN"
# 2.5 pc × 750 (the updated planned qty), no waste.
if grep -q '"source":"Snapshot"' "$TMPENV/out" && grep -q '"requiredQty":1875' "$TMPENV/out"; then echo "PASS  bom snapshot body"; PASS=$((PASS+1)); else echo "FAIL  bom snapshot body"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi

# The release guard: a style approved WITHOUT a BOM — its order can be created but not released.
probe "create style without bom"  201 POST /pdm/styles '{"code":"SMOKE-STY-02","name":"Smoke Shirt No Bom","buyerId":"'"$BUYER_ID"'","variants":[{"colorCode":"NAVY","sizeCode":"M"}]}' "$TOKEN"
NOBOM_STYLE_ID=$(first_id < "$TMPENV/out"); NOBOM_VERSION_ID=$(version_id < "$TMPENV/out")
probe "approve style without bom" 200 POST "/pdm/styles/$NOBOM_STYLE_ID/approve" "" "$TOKEN"
probe "create production order without bom" 201 POST /eng/production-orders '{"code":"SMOKE-PRO-02","styleVersionId":"'"$NOBOM_VERSION_ID"'","plannedQty":100,"orderDate":"2026-12-15","dueDate":"2027-01-15"}' "$TOKEN"
NOPROD_ID=$(first_id < "$TMPENV/out")
probe "production order bom (none)" 200 GET "/eng/production-orders/$NOPROD_ID/bom" "" "$TOKEN"
if grep -q '"source":"None"' "$TMPENV/out"; then echo "PASS  bom none body"; PASS=$((PASS+1)); else echo "FAIL  bom none body"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi
probe "release production order without bom" 422 POST "/eng/production-orders/$NOPROD_ID/release" "" "$TOKEN"
if grep -q '"code":"NO_RELEASED_BOM"' "$TMPENV/out"; then echo "PASS  no released bom code"; PASS=$((PASS+1)); else echo "FAIL  no released bom code"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi

probe "create shipment"        201 POST /shp/shipments '{"code":"SMOKE-SHP-01","customerOrderId":"'"$ORDER_ID"'","facilityId":null,"cartons":10,"shipmentDate":"2026-12-20","carrier":"Smoke Cargo","consignmentNo":"CN-SMOKE-01"}' "$TOKEN"
SHP_ID=$(first_id < "$TMPENV/out")
probe "update shipment"        200 PUT "/shp/shipments/$SHP_ID" '{"customerOrderId":"'"$ORDER_ID"'","facilityId":null,"cartons":15,"shipmentDate":"2026-12-20","carrier":"Smoke Cargo","consignmentNo":"CN-SMOKE-01","expectedRevision":1}' "$TOKEN"
probe "update shipment stale"  409 PUT "/shp/shipments/$SHP_ID" '{"customerOrderId":"'"$ORDER_ID"'","facilityId":null,"cartons":99,"shipmentDate":"2026-12-20","expectedRevision":99}' "$TOKEN"
# Pack list (R-SHP-1): the read model, the whole-list replace, and both dispatch refusals. Every
# probe here is authenticated (the per-user bucket), so the anonymous pacing below is untouched.
# The order's single size is NAVY / M at 60.
probe "pack list read (empty)" 200 GET "/shp/shipments/$SHP_ID/pack-list" "" "$TOKEN"
if grep -q '"lines":\[\]' "$TMPENV/out"; then echo "PASS  pack list starts empty"; PASS=$((PASS+1)); else echo "FAIL  pack list starts empty"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi
# The read model's options are what the editor offers — the first one names the order's line.
ORDER_LINE_ID=$(grep -oE '"options":\[\{"orderLineId":"[0-9a-f-]{36}"' "$TMPENV/out" | head -1 | grep -oE '[0-9a-f-]{36}')
[ -n "$ORDER_LINE_ID" ] || { echo "FAIL: no order line id from the pack list read"; exit 1; }
probe "pack list replace"      200 PUT "/shp/shipments/$SHP_ID/pack-list" '{"expectedRevision":2,"lines":[{"orderLineId":"'"$ORDER_LINE_ID"'","colorCode":"NAVY","sizeCode":"M","cartons":3,"unitsPerCarton":10}]}' "$TOKEN"
probe "pack list over-allocate" 422 PUT "/shp/shipments/$SHP_ID/pack-list" '{"expectedRevision":3,"lines":[{"orderLineId":"'"$ORDER_LINE_ID"'","colorCode":"NAVY","sizeCode":"M","cartons":7,"unitsPerCarton":10}]}' "$TOKEN"
probe "dispatch pack carton mismatch" 422 POST "/shp/shipments/$SHP_ID/dispatch" "" "$TOKEN"
if grep -q '"code":"PACK_LIST_CARTON_MISMATCH"' "$TMPENV/out"; then echo "PASS  carton mismatch code"; PASS=$((PASS+1)); else echo "FAIL  carton mismatch code"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi
probe "create second shipment" 201 POST /shp/shipments '{"code":"SMOKE-SHP-02","customerOrderId":"'"$ORDER_ID"'","facilityId":null,"cartons":3,"shipmentDate":"2026-12-21","carrier":"Smoke Cargo","consignmentNo":"CN-SMOKE-02"}' "$TOKEN"
SHP2_ID=$(first_id < "$TMPENV/out")
probe "pack list replace (second)" 200 PUT "/shp/shipments/$SHP2_ID/pack-list" '{"expectedRevision":1,"lines":[{"orderLineId":"'"$ORDER_LINE_ID"'","colorCode":"NAVY","sizeCode":"M","cartons":3,"unitsPerCarton":10}]}' "$TOKEN"
probe "align consignment"      200 PUT "/shp/shipments/$SHP_ID" '{"customerOrderId":"'"$ORDER_ID"'","facilityId":null,"cartons":3,"shipmentDate":"2026-12-20","carrier":"Smoke Cargo","consignmentNo":"CN-SMOKE-01","expectedRevision":3}' "$TOKEN"
# Through the API no over-allocated state exists — every save is checked against every other
# shipment — so the dispatch re-check is reachable only when two saves race. The rival row is
# written straight to the table, as the race winner would have left it.
PG "$DB" "UPDATE shipment_line SET cartons = 6, qty = 60 WHERE shipment_id = '$SHP2_ID';" >/dev/null \
  || { echo "FAIL: could not write the rival pack row"; FAIL=$((FAIL+1)); }
probe "dispatch over-allocation" 422 POST "/shp/shipments/$SHP_ID/dispatch" "" "$TOKEN"
if grep -q '"code":"SHIPMENT_OVER_ALLOCATION"' "$TMPENV/out"; then echo "PASS  over-allocation code"; PASS=$((PASS+1)); else echo "FAIL  over-allocation code"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi
PG "$DB" "UPDATE shipment_line SET cartons = 3, qty = 30 WHERE shipment_id = '$SHP2_ID';" >/dev/null \
  || { echo "FAIL: could not restore the rival pack row"; FAIL=$((FAIL+1)); }
probe "dispatch shipment"      200 POST "/shp/shipments/$SHP_ID/dispatch" "" "$TOKEN"
probe "pack list read (dispatched)" 200 GET "/shp/shipments/$SHP_ID/pack-list" "" "$TOKEN"
probe "deliver shipment"       200 POST "/shp/shipments/$SHP_ID/deliver" "" "$TOKEN"

# Audit trail: the unfiltered page, then the entityType filter — every row a costing sheet.
probe "audit events"           200 GET "/audit/events?pageSize=20" "" "$TOKEN"
probe "audit events by entity" 200 GET "/audit/events?pageSize=20&entityType=cst.costing_sheet" "" "$TOKEN"
if grep -q '"command":"cst.costing.approve"' "$TMPENV/out" && ! grep -q '"entityType":"ord.customer_order"' "$TMPENV/out"; then echo "PASS  audit filter body"; PASS=$((PASS+1)); else echo "FAIL  audit filter body"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi
echo "== negative probes (expect 4xx) =="
probe "login wrong password"   401 POST /auth/login '{"email":"admin@tzl.demo","password":"nope"}'
probe "material with bad uom"  422 POST /pdm/materials '{"code":"SMOKE-RM-BAD","name":"Bad uom","category":"Fabric","baseUomCode":"BAD"}' "$TOKEN"
probe "unknown order id"       404 GET "/ord/customer-orders/00000000-0000-0000-0000-000000000000" "" "$TOKEN"
probe "unknown production order bom" 404 GET "/eng/production-orders/00000000-0000-0000-0000-000000000000/bom" "" "$TOKEN"

echo "== onboarding probes (plan 2026-12-01-onboarding-provisioning) =="
TS=$(date +%s)
probe "signup" 200 POST /org/tenants/signup '{"tenantName":"Smoke Wave","email":"smoke-'"$TS"'@acme.test","password":"'"$SEEDPW"'"}'
grep -q '"accessToken"' "$TMPENV/out" || { echo "FAIL: no token from signup"; exit 1; }
probe "second signup same email" 200 POST /org/tenants/signup '{"tenantName":"Smoke Wave Two","email":"smoke-'"$TS"'@acme.test","password":"'"$SEEDPW"'"}'
probe "ambiguous login" 200 POST /auth/login '{"email":"smoke-'"$TS"'@acme.test","password":"'"$SEEDPW"'"}'
if grep -q '"status":"ambiguous"' "$TMPENV/out"; then echo "PASS  ambiguous body"; PASS=$((PASS+1)); else echo "FAIL  ambiguous body"; sed -n '1,3p' "$TMPENV/out"; FAIL=$((FAIL+1)); fi
TENANT_ID=$(grep -oE '"tenantId":"[0-9a-f-]{36}"' "$TMPENV/out" | head -1 | cut -d'"' -f4)
probe "login with tenantId" 200 POST /auth/login '{"email":"smoke-'"$TS"'@acme.test","password":"'"$SEEDPW"'","tenantId":"'"$TENANT_ID"'"}'
if grep -q '"accessToken"' "$TMPENV/out"; then echo "PASS  tenantId login token"; PASS=$((PASS+1)); else echo "FAIL  tenantId login token"; FAIL=$((FAIL+1)); fi

# The API's anonymous bucket is 10 req/min/IP (fixed window); the block below
# makes 8 authless calls, so wait out the first block's window before firing.
echo "sleep 70: waiting out the anonymous rate-limit window"
sleep 70
echo "== invites + verification + settings probes (plan 2026-12-08-admin-invites-verification) =="
TS2=$(date +%s)
probe "invite-warmup signup" 200 POST /org/tenants/signup '{"tenantName":"Smoke Invites","email":"smoke-inv-'"$TS2"'@acme.test","password":"'"$SEEDPW"'"}'
VERIFY_URL=$(grep -oE '"verifyUrl":"[^"]+"' "$TMPENV/out" | head -1 | cut -d'"' -f4)
VRAW=${VERIFY_URL##*token=}
probe "verify token"       200 POST /iam/verify '{"token":"'"$VRAW"'"}'
probe "verify token reuse" 422 POST /iam/verify '{"token":"'"$VRAW"'"}'
probe "verify junk token"  422 POST /iam/verify '{"token":"deadbeef"}'
probe "create invite"      201 POST /iam/invites '{"email":"smoke-invitee-'"$TS2"'@acme.test","roleCodes":["Merchandiser"]}' "$TOKEN"
ACCEPT_URL=$(grep -oE '"acceptUrl":"[^"]+"' "$TMPENV/out" | head -1 | cut -d'"' -f4)
ARAW=${ACCEPT_URL##*invite/}
probe "accept invite"      201 POST /iam/invites/accept '{"token":"'"$ARAW"'","displayName":"Smoke Invitee","password":"'"$SEEDPW"'"}'
probe "accept reuse"       422 POST /iam/invites/accept '{"token":"'"$ARAW"'","displayName":"Smoke Again","password":"'"$SEEDPW"'"}'
probe "invitee login"      200 POST /auth/login '{"email":"smoke-invitee-'"$TS2"'@acme.test","password":"'"$SEEDPW"'"}'
ITOKEN=$(grep -oE '"accessToken":"[^"]+"' "$TMPENV/out" | head -1 | cut -d'"' -f4)
probe "self read"          200 GET /iam/users/current "" "$ITOKEN"
if grep -q '"emailVerified":false' "$TMPENV/out"; then echo "PASS  self read unverified"; PASS=$((PASS+1)); else echo "FAIL  self read unverified"; FAIL=$((FAIL+1)); fi
probe "resend verification" 200 POST /iam/verify/resend "" "$ITOKEN"
probe "settings get (admin)" 200 GET /org/tenants/current "" "$TOKEN"
probe "settings put"        200 PUT /org/tenants/current '{"name":"Smoke Wave","defaultLocale":"bn","requireMakerChecker":true}' "$TOKEN"
probe "settings put junk locale" 400 PUT /org/tenants/current '{"name":"Smoke Wave","defaultLocale":"fr","requireMakerChecker":false}' "$TOKEN"
probe "merch login"        200 POST /auth/login '{"email":"merchandiser@tzl.demo","password":"'"$SEEDPW"'"}'
MTOKEN=$(grep -oE '"accessToken":"[^"]+"' "$TMPENV/out" | head -1 | cut -d'"' -f4)
probe "settings get merch 403" 403 GET /org/tenants/current "" "$MTOKEN"
probe "self read (merch)"  200 GET /iam/users/current "" "$MTOKEN"

echo "== summary: $PASS passed, $FAIL failed =="
# Owner rule (2026-12-15): the test DB dies with the run (best-effort; the next
# boot's drop retries if this one fails).
PG postgres "DROP DATABASE IF EXISTS $DB WITH (FORCE)" >/dev/null 2>&1 \
  || echo "note: scratch DB $DB left behind — next run's drop will retry"
[ "$FAIL" -eq 0 ]
