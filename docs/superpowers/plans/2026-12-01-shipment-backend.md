# Shipment Backend (SHP) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Land the shipment module — consignments against a confirmed customer order, with the dispatch decision freezing the consignment and delivery closing it — backend-only (owner ordering: all backend APIs before any frontend).

**Architecture:** New module `Rmg.Modules.Shipment` mirroring the Costing/Sampling/Production slice shape: one aggregate `Shipment` + `shipment` table (public schema), Draft → Dispatched → Delivered (Delivered final), raw cross-module reads (customer order status), audit + outbox per command, additive permissions (33 → 37; production confirmed 29 → 33 @ db99d50), demo seed SHP-001. No web screens in this wave.

**Tech Stack:** .NET 11 / EF Core 10 + Npgsql 10.0.3 / xUnit. No new dependencies.

**Spec:** the roadmap is THIN on shipment (verified 2026-12-01): `ROADMAP.md` names it only as next-up backend ("sampling → production → shipment") and in "Deferred beyond pilot"; the coding-spec docx has NO shipment volume; no SHP/CHD codes exist anywhere in docs/. Scope is derived per FND-029's "validate with factory workflows" — the sampling plan's extension precedent. The only real spec anchors: ORD's `delivery_schedule` rows (ship_date/qty per order line, 01_Plan.md Task 14) and the sampling round-type "Shipment" (R-SMP-1) — this module generalizes the shipment step of a confirmed order. House patterns to copy: the Production/Sampling slices (`SamplingService`/`SamplingController`/`SamplingEndpointTests` — single aggregate, one decision command).

## Binding rulings (ledger these on execution)

- **R-SHP-1 scope:** pilot = the shipment consignment against ONE confirmed customer order. Single aggregate, no line children — per-line carton/pack detail and delivery_schedule reconciliation are DEFERRED (ledger: the consignment records totals only; line-level pack lists arrive with the frontend wave's needs). You ship a Confirmed order, never a Draft.
- **R-SHP-2 names:** routes `/api/v1/shp/shipments`; table `shipment` (public); event `shp.shipment.changed.v1` (confirmed — landed events use the `.v1` suffix: `smp.sampling.round.changed.v1`, `eng.production.order.release.changed.v1`); audit entityType `shp.shipment`, commands `shp.shipment.create|dispatch|deliver`.
- **R-SHP-3 state machine:** Draft → Dispatched → Delivered, Delivered final (no reverse/cancel in pilot — ledger; a mis-dispatched consignment is handled by not delivering it and creating replacements, R-ENG-3/R-SMP-3 precedent). Dispatch = the single decision command: maker-checker-guarded (creator cannot dispatch own shipment when the tenant flag is on), NOT revision-guarded (xmin backstop only, R-SMP-5/R-ENG-3 precedent). Delivered confirmation is operational, NOT a decision: `shp.shipment.edit`-gated, NO maker-checker (the warehouse confirms receipt — waiting for a second maker would block the dock), Dispatched-only.
- **R-SHP-4 permissions:** 4 new codes → catalogue 33 → 37 (confirmed — production landed 29 → 33 @ db99d50): `shp.shipment.read/create/edit/dispatch`. Grants: Merchandiser += read/create/edit; Approver += read/dispatch. Delivery gated by `shp.shipment.edit` (the preparer-side warehouse confirmation, mirroring sampling's send-by-edit rule).
- **R-SHP-5 gates:** create requires the customer order Confirmed (404 unknown / 422 `ORDER_NOT_CONFIRMED` — ORD-001 Confirmed exists in the demo seed, you ship a real order) AND a positive carton count (400 field error; service + DB CHECK) AND a non-empty shipment date. Junk carrier/consignmentNo/dates → VALIDATION_FAILED per-field.
- **R-SHP-6 demo seed:** `DemoShipmentSeedAsync` — SHP-001 (Dispatched) against ORD-001, own guard + soft skips, boot call guarded on the shipment migration id `99991231235963_006_ShipmentFks` (confirmed — production landed `99991231235962_005_ProductionFks` @ db99d50).
- **R-SHP-7 wire shape:** facilityId binds `Guid?` (the costing lesson, R-ENG-7 precedent); carrier/consignmentNo are plain strings; the integration tests mirror the client wire shape.

## Global Constraints

Itemized explicitly (verbatim content of the costing plan's Global Constraints — the sampling and production plans reference it; this plan does not chain the reference):

- .NET SDK pinned `11.0.100` (`global.json`); EF Core **10.x** + Npgsql **10.0.3**; never EF 11.
- Envelope: success `{ data, meta }`; errors RFC 9457 problem+json with stable `code` + `errors[]` + `correlationId`. Money `numeric(18,2)`-family + `currency char(3)`; quantities `numeric(18,4)`; UTC `timestamptz`; UUID PKs; `tenant_id` inside every unique key/composite FK (R-6).
- All tables in `public` (single-schema ruling, 2026-11-29); no per-module PG schemas.
- Tenant `tid`/`sub`/`perm` only from JWT claims (R-2). Permission check on every endpoint; tenant scoping on every query.
- No new dependencies. TDD: failing test watched first. Conventional Commits + `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>` (owner's standing order). Agent verification boots on API 5101 / web 3101, stopped after use.
- Standing order: gate-green waves commit + push to `origin main` without asking.

## Review Focus

1. **Deliver-after-deliver** — double deliver → `INVALID_STATE`, no second event/audit (state-table pin).
2. **Shipment code race** — concurrent creates, same code → one clean `SHP_SHIPMENT_CODE_TAKEN`, never 500 (23505 → house problem).
3. **Cross-tenant shipment id** — rival tenant's shipment id → 404 problem+json, indistinguishable.
4. **TenantScopedDbContext filter block** — the shipment entity MUST get its additive filter block or reads silently vanish (costing/sampling/production ledger lesson) — reviewer verifies the block exists.
5. **Dispatch/deliver asymmetry** — dispatch is maker-checker-guarded, deliver is not; reviewer verifies the guard sits on dispatch only and the tests pin BOTH sides (not just the guarded one).

---

### Task 1: Shipment domain + unit tests

**Files:** Create `src/Modules/Shipment/{Domain/Shipment.cs, Contracts/ShpDtos.cs, Contracts/IShipmentApi.cs}`; Test `tests/Unit/ShipmentStateTests.cs`.

**Interfaces (produces):** `Shipment : TenantEntity` — Code, CustomerOrderId, FacilityId (Guid?), Cartons int > 0 (service + DB CHECK), ShipmentDate DateOnly, Carrier?, ConsignmentNo?, Status ("Draft"), DispatchedAtUtc?, DeliveredAtUtc?; methods `Dispatch(actor, DateTime nowUtc)` (Draft only → InvalidStateProblem; sets DispatchedAtUtc), `Deliver(actor, nowUtc)` (Dispatched only → InvalidStateProblem; sets DeliveredAtUtc; final — no method un-sets it). DTOs: `ShipmentCreateRequest(string? Code, Guid CustomerOrderId, Guid? FacilityId, int Cartons, DateOnly ShipmentDate, string? Carrier, string? ConsignmentNo)`, `ShipmentDto(Id, Code, CustomerOrderId, FacilityId?, Cartons, ShipmentDate, Carrier?, ConsignmentNo?, Status, Revision, DispatchedAtUtc?, DeliveredAtUtc?)`. `IShipmentApi` — Create/Dispatch/Deliver/List(keyset)/Find, mirroring ISamplingApi.

- [x] **Step 1:** Failing `tests/Unit/ShipmentStateTests.cs` — state table: Draft→Dispatch ok (DispatchedAtUtc set); Dispatched→Deliver ok (DeliveredAtUtc set); Dispatched→Dispatch throws InvalidStateProblem; Draft→Deliver throws InvalidStateProblem; Delivered → any move throws (exact-type pin); Delivered row keeps DispatchedAtUtc/DeliveredAtUtc immutable.
- [x] **Step 2:** Run → FAIL. Watch. **Step 3:** Implement. **Step 4:** Run → PASS.
- [x] **Step 5:** Commit `feat(shipment): shipment consignment domain and state machine`.

### Task 2: Tables, module plumbing, command surface

**Files:** Create module Infrastructure (`ShipmentConfigurations.cs` — table `shipment`, CHECKs `ck_shipment_status IN ('Draft','Dispatched','Delivered')` + `ck_shipment_cartons > 0`, unique (tenant_id, code), AK (tenant_id, id); `ShipmentRepository.cs`; `ShipmentConfig.cs` — AddShipmentApi), Application (`ShipmentService.cs` + `IShipmentRepository` + `OrdCustomerOrderRef` raw read model), `src/Api/Controllers/ShipmentController.cs`; Modify `RmgDbContext.cs`, `TenantScopedDbContext.cs` (+filter block — costing lesson), `Database.csproj`, `Api.csproj`, `Program.cs` (Api: AddShipmentApi + boot demo guard on the shipment migration id; Database: reset-path demo call), `Seeder.cs` (4 rows + grants + `DemoShipmentSeedAsync` + using), `DbReset.cs` (whitelist += shipment); Migrations: scaffold `ShipmentTables` + hand-written `99991231235963_006_ShipmentFks` (composite FK → customer_order) (confirmed vs landed `99991231235962_005_ProductionFks`); Tests: `tests/Integration/Modules/Shipment/ShipmentEndpointTests.cs` (lifecycle, gates, race, cross-tenant, pagination, demo seed — mirror SamplingEndpointTests), `PermissionMatrixTests.cs` (+4 probes, read sweep, write-chain), `SeedGrantsTests.cs` + `HarnessTests.cs` (33→37, confirmed @ db99d50), `ContractTests.cs` (+5 paths, snapshot regen), Unit csproj + Integration csproj + RMG.slnx refs.

**Interfaces:** mirror SamplingService/SamplingRepository/SamplingController exactly (change-set-only repo, keyset page on code; raw-SQL customer-order status read via `OrdCustomerOrderRef`; maker-checker raw read; 23505 → `SHP_SHIPMENT_CODE_TAKEN`; validation order shape → fields → duplicate code → order 404/ORDER_NOT_CONFIRMED; dispatch command maker-checker-guarded, deliver NOT; audit `shp.shipment.create|dispatch|deliver`; SaveAsync wrap `SHP_SHIPMENT_REVISION_CONFLICT`).

- [x] **Step 1:** Failing integration tests (15): `ShipmentLifecycle_Create_Dispatch_Deliver`, `Deliver_Twice_422_INVALID_STATE`, `Deliver_FromDraft_422_INVALID_STATE`, `Dispatch_WithoutPerm_403`, `Dispatch_MakerChecker_422` (flag flip after create), `Deliver_WithEditPerm_Ok_NoMakerChecker` (same-role deliver passes), `Create_DraftOrder_422_ORDER_NOT_CONFIRMED` (you produce a Draft order fixture), `Create_UnknownOrder_404` (problem+json), `Create_ZeroCartons_400`, `Create_BadShipmentDate_400`, `Create_DuplicateCode_422`, `Concurrent_Creates_SameCode_Loser_Gets_House_4xx`, `CrossTenant_ShipmentId_404`, `List_Pagination_Cursor` (fixtures sorting before SHP-001), `DemoSeed_ProducesShp001`.
- [x] **Step 2:** Run → FAIL. Watch. **Step 3:** Implement all + pins + snapshot regen. **Step 4:** `dotnet test` all four → PASS.
- [x] **Step 5:** Commit `feat(shipment): shipments — module, dispatch/delivery surface, permissions, demo SHP-001`.

### Task 3: Gate + docs + push

- [x] **Step 1:** Full gate: 4 suites + web build/lint + vitest + E2E + smoke (web untouched — E2E confirms no regression).
- [x] **Step 2:** Verify no PENDING-CONFIRM tags remain (controller reconciled all against landed production @ db99d50: catalogue 33, migration `99991231235962_005_ProductionFks`, `.v1` event naming); ROADMAP status + plan checkboxes; commit `docs(roadmap): shipment backend landed` and push.

## Review Focus pins → tests

1. Deliver-after-deliver → `Deliver_Twice_422_INVALID_STATE` + state table (Tasks 1–2).
2. Race → `Concurrent_Creates_SameCode_Loser_Gets_House_4xx` (Task 2).
3. Cross-tenant → `CrossTenant_ShipmentId_404` (Task 2).
4. Filter block → reviewer check + `List_Pagination_Cursor` would return empty without it (Task 2).
5. Dispatch/deliver asymmetry → `Dispatch_MakerChecker_422` + `Deliver_WithEditPerm_Ok_NoMakerChecker` pin both sides (Task 2).
6. Order gate → `Create_DraftOrder_422_ORDER_NOT_CONFIRMED` (Task 2).

## Note (2026-12-31): R-SHP-1's pack-list part landed

R-SHP-1 deferred "per-line carton/pack detail" until the frontend wave needed it. That part is now built on branch `feat/shipment-pack-list`; the history above stays as written.

- Table `shipment_line`: one row per packed order-line size, `qty` derived (cartons × units per carton) and CHECKed. Migration `20270101164251_IamConcurrencyIndexShipmentLineBomSnapshot` (the 2027-01-01 cycle-1 consolidation folded this lane's `20261231063551_ShipmentLineTable` scaffold and its hand-written `99991231235965_008_ShipmentLineFks`, the raw composite FK into `order_line`, into one migration).
- `PUT` and `GET /api/v1/shp/shipments/{id}/pack-list`. The replace swaps the whole list while the shipment is Draft (revision-guarded; state is checked before the revision, like the field edit). The read model also lists every ordered size of the order with the quantity still open, so the web editor needs no `ord.*` permission.
- The invariant the spec names (SHP-0161..0163, SHP-0169..0171) — shipment allocation cannot exceed open order quantity — is checked on the write and again at dispatch. The open quantity of a size is its ordered quantity minus what the order's other shipments pack, whatever their status.
- Dispatch now reconciles a shipment that has lines: the pack list's carton total must equal the consignment's cartons. A shipment with no lines is a totals-only consignment and still dispatches — the pilot behavior, kept for seeded and in-flight data.
- No new permission code: the read model rides `shp.shipment.read`, the replace rides `shp.shipment.edit`.
- Still deferred from R-SHP-1: packing instructions and labels, carton and pallet build with SSCC, export documents, and `delivery_schedule` reconciliation.
