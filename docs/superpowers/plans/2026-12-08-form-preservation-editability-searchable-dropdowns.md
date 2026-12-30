# Form Preservation + Editability + Searchable Dropdowns Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Validation failures never clear a form; every pilot record gets an edit path (backend update endpoint + web affordance); every `<select>` becomes an accessible type-to-filter combobox — all with no new dependencies.

**Architecture:** R1 extends the four value-losing action states to echo submitted values back (`defaultValue`/`defaultChecked` re-render, the owner-pinned fix shape). R3 adds ONE hand-rolled combobox (`lib/combobox.ts` pure logic + `components/Combobox.tsx`) consumed by all 16 select sites — uncontrolled forms via a `name`-carrying hidden input, controlled payload forms via `value`/`onValueChange`. R2 adds one PUT endpoint per module (perm-gated, `ExpectedRevision` compare → `RevisionConflictProblem` 409 with xmin token as backstop, audit + outbox + one SaveAsync, Draft-only per each state machine) and a `/edit` route per entity reusing the create form with an `initial` prop.

**Tech Stack:** .NET minimal controllers + xUnit (Unit/Integration/Security/Contract), OpenAPI snapshot (`contracts/openapi/openapi.json`), Next.js 16 / React 19 / Tailwind v4, vitest (pure logic only), Playwright (`tests/E2E`), `scripts/smoke.sh`. No new npm or NuGet dependencies.

**Spec:** `docs/ROADMAP.md:24-28` — the owner-directed wave recording (2026-12-08). The plan argues from it; executors read both.

## Global Constraints

- No new npm or NuGet dependencies (standing ruling; the combobox is hand-rolled).
- Conventional Commits + `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>`; commit + push each gate-green task to `origin main` without asking (house standing order, `CLAUDE.md`). Work happens on `main`, no worktree (house precedent).
- Every dict key lands in `apps/web/src/lib/i18n/en.ts` AND `bn.ts` in the same commit; bn strings real Bangla; parity is compile-time via `Dict` (`getDict.ts`).
- Errors are `RmgProblem` codes only; responses are `Envelope<T>.Of(...)`; 422 validation via `ValidationProblem`/`RmgProblemException` with camelCase field-error maps; conflicts are 409 `*_REVISION_CONFLICT` via `RevisionConflictProblem`.
- Update endpoints are NOT `[Idempotent]` (house rule: only retryable-money moments carry it).
- Audit command strings `<module>.<resource>.updated`; outbox event types `<module>.<aggregate>.master.update.changed.v1` (child rows: `pdm.bom.line.update.changed.v1`) — matches the `*.creation.changed.v1` naming.
- Update DTOs carry `int ExpectedRevision` (the `OrderConfirmRequest` pattern); service compares against `entity.Revision` → 409; the xmin shadow concurrency token stays as the race backstop (existing `SaveAsync` catch → `<AGG>_REVISION_CONFLICT` 409).
- Business codes are immutable post-create (no code field on any update DTO; edit forms render code read-only). Ruled because codes are downstream references and code-taken races are create-time concerns.
- Contract suite: any route change requires `scripts/export-openapi.ps1` snapshot refresh + `RequiredPaths` row in the SAME commit.
- Permission matrix: every new route gets a `RouteProbes` row in `tests/Integration/Modules/PermissionMatrixTests.cs` the same commit.
- Machine lessons (memory, 2026-12): stop dev servers before rebuilds (bin DLL locks); heavy gates foreground sequential; E2E (3101/5101) and smoke both use `rmg_t23_scratch` — never concurrently; kill orphaned 3101/5101 listeners before E2E.
- Gate cadence ruling: per task run the touched dotnet suites + web build/lint/vitest + targeted E2E (`--grep`); the FULL gate (all four dotnet suites, full E2E, smoke) runs at Task 11. Records the onboarding-wave cadence.

## Review Focus

1. **Keyboard-only combobox use:** Enter must select the active option WITHOUT submitting the form; Escape closes the list before bubbling (no dialog yank); ArrowDown/Up wrap; Tab keeps the selection and closes. Pinned: Task 1 E2E keyboard probe; Task 3 OrderForm journey.
2. **Stale-revision edit conflict:** two merchants edit the same Draft; the second save gets a 409 banner with a refresh link — never a silent overwrite. Pinned: Task 7 conflict journey (harness `apiPut` bump, stale submit → banner).
3. **Edit after a decision command must be impossible both ways:** the API 422s `INVALID_STATE` on non-Draft updates AND the UI hides the Edit affordance by status (not just perm). Pinned: per-module integration wrong-state tests + detail-page status gating (Tasks 4–10).
4. **Cross-tenant update id:** PUT with another tenant's GUID → 404, indistinguishable from unknown (tenant query filter), never a partial write. Pinned: one cross-tenant PUT 404 integration test per module (Tasks 4–10).
5. **Preservation with non-Latin input:** a failed create on `/bn/buyers/new` with Bangla text keeps every field's Bangla value intact (`dir="auto"` untouched). Pinned: Task 2 preservation E2E probe on the bn locale.

---

### Task 1: Combobox foundation — pure logic + component + first swap (MaterialForm base UOM)

**Files:**
- Create: `apps/web/src/lib/combobox.ts`, `apps/web/src/lib/combobox.test.ts`
- Create: `apps/web/src/components/Combobox.tsx`
- Modify: `apps/web/src/components/materials/MaterialForm.tsx` (base-UOM select :95 → Combobox)
- Test: `apps/web/src/lib/combobox.test.ts`, `tests/E2E/screens.spec.ts` (+1 test)

**Interfaces:**
- Produces:
  - `filterOptions(options: {id: string; label: string}[], query: string): {id: string; label: string}[]` — case-insensitive substring on `label`, order preserved, empty/whitespace query → all.
  - `nextActive(active: number, count: number, key: "ArrowDown" | "ArrowUp" | "Home" | "End"): number` — wraps (-1 = none → ArrowDown → 0, ArrowUp → count-1); count 0 → -1.
  - `Combobox(props: {options: {id: string; label: string}[]; value: string; onValueChange: (id: string) => void; id: string; name?: string; placeholder?: string; describedBy?: string; invalid?: boolean; disabled?: boolean; className?: string})` — client component; `name` renders `<input type="hidden" name value>`; text input `role="combobox"`, `aria-expanded`, `aria-controls`, `aria-activedescendant`, `aria-autocomplete="list"`, `aria-invalid`, `aria-describedby`, `autoComplete="off"`; `ul role="listbox"` with `li role="option"` + `aria-selected`; keyboard: ArrowDown/Up/Home/End move (+open), Enter selects active + `preventDefault`, Escape closes list + `stopPropagation` when open, Tab closes keeping value; click selects; blur closes; input text filters; on select the input shows the chosen label.
- Consumes: nothing new.

- [x] **Step 1: Write failing vitest** — `filterOptions` case-insensitive + substring + order + empty query; `nextActive` wrap from -1, from last, Home/End, count 0.
- [x] **Step 2:** `npm test -- combobox` in apps/web → FAIL (module missing).
- [x] **Step 3:** Implement `lib/combobox.ts` + `components/Combobox.tsx`.
- [x] **Step 4:** Same command → PASS.
- [x] **Step 5:** Swap MaterialForm's base-UOM select: `useState` for `baseUomCode` (init `state.values?.baseUomCode ?? ""` — forward-compatible with Task 2), `<Combobox name="baseUomCode" …>` replacing the `<select>`, keep the existing `<label htmlFor>` + error `<p>` wiring (`describedBy`, `invalid`).
- [x] **Step 6:** `npm run build && npm run lint` → green.
- [x] **Step 7: E2E probe** in `screens.spec.ts` near the materials create probe: open `/en/materials/new`, type a fragment of a UOM label into the combobox, assert the rendered `role="option"` count is smaller than the full UOM seed list, ArrowDown + Enter selects (assert visible label + hidden input value), then submit the create with valid fields and land on the materials list. Run `npx playwright test screens.spec --grep "searchable"` from `tests/E2E` → green.
- [x] **Step 8:** Commit `feat(web): accessible searchable combobox + material base-UOM swap`.

### Task 2: Form preservation — the four value-losing forms

**Files:**
- Modify: `apps/web/src/lib/actions/buyers.ts` (BuyerFormState :8-14, createBuyer), `materials.ts` (MaterialFormState), `users.ts` (UserFormState :20-24), `boms.ts` (BomActionState :8-16, addLine)
- Modify: `apps/web/src/components/buyers/BuyerForm.tsx`, `materials/MaterialForm.tsx`, `users/UserForm.tsx`, `boms/BomForms.tsx` (AddLineForm :51)
- Test: `tests/E2E/screens.spec.ts` (+2 tests)

**Interfaces:**
- Produces (the echo shape later edit forms rely on):
  - `BuyerFormState += values?: {name: string; phone: string; email: string; address: string; contacts: {contactName: string; contactEmail: string; contactPhone: string}[]}`
  - `MaterialFormState += values?: {code: string; name: string; baseUomCode: string}`
  - `UserFormState += values?: {email: string; displayName: string; roleCodes: string[]}`
  - `BomActionState += values?: {materialId: string; quantity: string; uomCode: string; wastePct: string}`
- Behavior: each action builds `values` from FormData BEFORE the fetch (contacts zipped from `getAll` trios; roleCodes from `getAll("roleCodes")`) and returns it on EVERY error branch (422 banner branch AND code-taken field branch). Success/redirect paths omit `values`.
- Components: every input gains `defaultValue={state.values?.x}` (undefined when absent — React 19's action-reset then restores it after each failed action); role checkboxes gain `defaultChecked={state.values?.roleCodes.includes(code)}`; BuyerForm contact row count = `Math.max(rows.length, state.values?.contacts.length ?? 0)` with per-row `defaultValue` from `values.contacts[i]` (rows state mechanics unchanged); AddLineForm's two selects gain `defaultValue={state.values?.materialId}` / `?.uomCode` (replacing the hardcoded `defaultValue=""` at :87/:132) — their Combobox swap is Task 3.

- [x] **Step 1: E2E probes first (RED)** in `screens.spec.ts`:
  - `create form failure preserves entered values (buyer + contact row)`: `/en/buyers/new` → fill name + one contact row → submit with a blank code → the per-field code error renders → assert the name input's value AND the contact name/email inputs' values are unchanged.
  - same journey on `/bn/buyers/new` with Bangla name/contact text (Review Focus 5).
  - `user create failure preserves values + checked roles`: `/en/users/new` → fill email/displayName, tick two roles → submit with a duplicate seeded email → EMAIL_TAKEN field error → inputs + both checkboxes still set.
- [x] **Step 2:** `npx playwright test screens.spec --grep "preserves"` → FAIL (values wiped).
- [x] **Step 3:** Implement the action echoes + component `defaultValue`/`defaultChecked` wiring.
- [x] **Step 4:** Same command → PASS.
- [x] **Step 5:** `npm run build && npm run lint && npm test` (vitest) → green.
- [x] **Step 6:** Commit `feat(web): validation failures preserve submitted form values (buyer/material/user/bom-line)`.

### Task 3: Combobox sweep — remaining 15 selects + a11y list additions

**Files:**
- Modify: `boms/BomForms.tsx` (AddLineForm material :82 + uom :127 → Combobox, hidden-input pattern, value init from `state.values`), `styles/StyleForm.tsx` (buyer :157 → Combobox + local selected state feeding the hidden `buyerId`), `orders/OrderForm.tsx` (buyer :183 — keep the currency-autofill side effect inside `onValueChange` — and line version :307 — matrix-swap side effect likewise), `costing/CostingForm.tsx` (version :190, head :335, material :357, uom :379), `sampling/CreateRoundPanel.tsx` (:112, :140), `production/CreateOrderPanel.tsx` (:118, :147), `shipment/CreateShipmentPanel.tsx` (:119, :148)
- Modify: `tests/E2E/wave1-a11y.spec.ts` (PAGES += `/en/buyers/new`, `/en/styles/new`, `/en/orders/new`, `/en/costing/new`), `tests/E2E/screens.spec.ts` (+1 test)

**Interfaces:**
- Consumes: Task 1's `Combobox` (controlled payload forms pass `value`/`onValueChange`; no `name` — the hidden `payload` input already serializes).

- [x] **Step 1:** Swap all 15 selects; optional selects (facility ×2) keep their empty-string value semantics (`""` → nullable GUID binding) via the combobox placeholder; per-line selects (CostingForm material/uom, OrderForm version) get ids namespaced per row index so `aria-controls`/`aria-activedescendant` stay unique.
- [x] **Step 2:** `npm run build && npm run lint && npm test` → green.
- [x] **Step 3: E2E** — `order form comboboxes: keyboard select buyer + style version, Draft created`: `/en/orders/new` → type-to-filter + ArrowDown/Enter on the buyer combobox (currency autofill still fires — assert the currency field), add a line, keyboard-select the style version, fill the grid, submit → Draft. Run `npx playwright test screens.spec --grep "comboboxes"` → green.
- [x] **Step 4:** Full a11y sweep `npx playwright test wave1-a11y.spec` → green (26 + 4 pages; the combobox markup passes wcag2a/2aa under axe).
- [x] **Step 5:** Commit `feat(web): all selects become searchable comboboxes`.

### Task 4: Buyer edit (backend + web + contacts replace)

**Files:**
- Modify: `src/Modules/Merchandising/Contracts/` (+`BuyerUpdateRequest(string Name, string? Phone, string? Email, string? Address, List<ContactInput>? Contacts, int ExpectedRevision)`, `IMerchandisingApi` +`UpdateBuyerAsync`), `Application/BuyerService.cs` (+update: validate, replace contacts when provided, `Touch`, audit `ord.buyer.updated`, outbox `ord.buyer.master.update.changed.v1`, one SaveAsync; stale → `RevisionConflictProblem` 409), `Infrastructure` repo (+update seam)
- Modify: `src/Api/Controllers/BuyersController.cs` (+`[HttpPut("{id}")] [RequirePerm("ord.buyer.manage")]` → 200 `Envelope<BuyerDto>`)
- Modify: `tests/Contract/ContractTests.cs` (RequiredPaths += `PUT /api/v1/ord/buyers/{id}`), `tests/Integration/Modules/PermissionMatrixTests.cs` (RouteProbes row), `tests/Integration/Modules/Merchandising/BuyerEndpointTests.cs` (+4)
- Modify web: `apps/web/src/lib/actions/buyers.ts` (+`updateBuyer(lang, id, formData)` echoing values + carrying `currentRevision` on conflict), `apps/web/src/app/[lang]/(full)/buyers/[id]/page.tsx` (Edit link gated `can("ord.buyer.manage")`), create `buyers/[id]/edit/page.tsx` (fetch buyer → BuyerForm with `initial`), `components/buyers/BuyerForm.tsx` (+`initial?: BuyerDto`, `submitLabel`, hidden idempotency unchanged), `lib/i18n/en.ts`+`bn.ts` (`buyers.detail.edit`, `buyers.form.update`, `buyers.form.editTitle`)
- Modify: `tests/E2E/harness.ts` (+`apiPut`), `tests/E2E/screens.spec.ts` (+1), `scripts/smoke.sh` (+2 probes)

**Integration tests (RED first, in `BuyerEndpointTests.cs`):**
- `UpdateBuyer_200_FieldsChanged_AuditOutbox` — update name+contacts → 200, revision +1, fields changed, exactly 1 audit + 1 outbox row for the command.
- `UpdateBuyer_StaleRevision_409` — wrong ExpectedRevision → 409 `BUYER_REVISION_CONFLICT`.
- `UpdateBuyer_ContactsReplacedAtomically` — 2 contacts → 1 contact; DB shows exactly 1 row for the buyer.
- `UpdateBuyer_CrossTenant_404` — other tenant's buyer id → 404.

- [x] **Step 1:** Write the 4 failing integration tests (login/seed per `CreateBuyer_201` pattern, BuyerEndpointTests.cs:93-131). Run `dotnet test tests/Integration --filter "FullyQualifiedName~UpdateBuyer"` → FAIL (405/no route).
- [x] **Step 2:** Implement DTO + service + repo + controller. Same command → PASS.
- [x] **Step 3:** Matrix row + RequiredPaths row; `dotnet test tests/Integration --filter "FullyQualifiedName~PermissionMatrix"` and `dotnet test tests/Contract` → green (snapshot unchanged — refresh via `scripts/export-openapi.ps1` and commit it if it diffs).
- [x] **Step 4:** Web edit route + form `initial` + action + dicts (en+bn). `npm run build && npm run lint` → green.
- [x] **Step 5: E2E** `buyer edit journey: Edit link → change name + contacts → save → detail reflects` (+ inline `AxeBuilder` on the edit page, wcag2a/2aa) → green via `--grep "buyer edit"`.
- [x] **Step 6: Smoke** probes: PUT happy 200 + stale 409. `bash scripts/smoke.sh` → green (count +2).
- [x] **Step 7:** Commit `feat(buyers): buyer update endpoint + edit screen` and push.

### Task 5: Material edit (+ permission catalogue 37→38)

**Files:**
- Modify: `src/Modules/Identity/Application/PermissionCatalogue.cs` (+`pdm.material.edit`; Merchandiser role array += it — Admin inherits AllCodes; additive seed upgrade re-grants on boot), `src/Modules/ProductEngineering/Contracts/` (+`MaterialUpdateRequest(string Name, string BaseUomCode, int ExpectedRevision)`), `Application/MaterialService.cs` (+update: baseUomCode must exist → 400 field error; audit `pdm.material.updated`; outbox `pdm.material.master.update.changed.v1`; stale → 409 `MATERIAL_REVISION_CONFLICT`), `Infrastructure` repo, `src/Api/Controllers/MaterialsController.cs` (+PUT, `[RequirePerm("pdm.material.edit")]`)
- Modify: `tests/Contract/ContractTests.cs`, `tests/Integration/Modules/PermissionMatrixTests.cs`, `tests/Integration/Modules/Pdm/MaterialEndpointTests.cs` (+4: happy/stale/unknown-uom/cross-tenant)
- Modify web: `lib/actions/materials.ts` (+`updateMaterial`), `components/materials/MaterialForm.tsx` (+`initial`, code rendered read-only when editing), `app/[lang]/(full)/materials/page.tsx` (per-row Edit link gated `can("pdm.material.edit")` — materials has no detail page, ruled), create `materials/[id]/edit/page.tsx`, dicts en+bn (`materials.table.edit`, `materials.form.update`, `materials.form.editTitle`)
- Modify: `tests/E2E/screens.spec.ts` (+1), `scripts/smoke.sh` (+2)

- [x] Steps mirror Task 4's shape: 4 RED integration tests → implement backend → matrix + contract (snapshot refresh same commit) → web route/row-link/dicts → E2E `material edit journey` (+inline axe) → smoke +2 → commit `feat(materials): material update endpoint + edit screen (+pdm.material.edit perm)` and push.

### Task 6: Style edit + BOM line edit

**Files:**
- Modify backend styles: Contracts (+`StyleUpdateRequest(string? Name, Guid BuyerId, int ExpectedRevision)`), `StyleService.cs` (+update — guard: `Style` must be Draft (`InvalidStateProblem` otherwise; unit-pinned), buyer must exist → 404; audit `pdm.style.updated`; outbox `pdm.style.master.update.changed.v1`; stale → 409), `src/Api/Controllers/StylesController.cs` (+PUT `[RequirePerm("pdm.style.edit")]` — the perm the matrix already reserves, PermissionMatrixTests.cs:18-19)
- Modify backend boms: Contracts (+`BomLineUpdateRequest(Guid MaterialId, decimal Quantity, string UomCode, decimal? WastePct, int ExpectedRevision)`), `BomService.cs` (+`UpdateLineAsync` — guard BOM Draft; material exists; uom valid (reuse add-line's map); audit `pdm.bom.line.updated`; outbox `pdm.bom.line.update.changed.v1`; stale → `BOM_REVISION_CONFLICT`), `BomsController.cs` (+PUT `{id}/lines/{lineId}` `[RequirePerm("pdm.bom.edit")]`)
- Modify: `tests/Unit/PdmStateTests.cs` (+`Edit_AfterApproved_Throws` style + `UpdateLine_AfterReleased_Throws` bom guards), ContractTests (+2 RequiredPaths), PermissionMatrixTests (+2 rows), `tests/Integration/Modules/Pdm/StyleEndpointTests.cs` (+4: happy/stale/wrong-state/cross-tenant), `BomEndpointTests.cs` (+4 same set + invalid-uom)
- Modify web styles: `lib/actions/styles.ts` (+`updateStyleAction(lang, id, formData)` returning the `StyleActionResult` shape), `components/styles/StyleForm.tsx` (+`initial`, submitLabel), `app/[lang]/(full)/styles/[id]/edit/page.tsx`, styles detail Edit link gated `can("pdm.style.edit") && status==="Draft"`, dicts
- Modify web boms: `lib/actions/boms.ts` (+`updateLine` echoing values), `components/boms/BomForms.tsx` (+`EditLinePanel` per-line inline editor — Comboboxes + qty/waste, visible Draft-only + `pdm.bom.edit`), bom page wires it per row, dicts (`boms.line.edit`, `boms.line.update`)
- Modify: `tests/E2E/screens.spec.ts` (+2: style edit journey, bom line edit journey), `scripts/smoke.sh` (+3: style PUT, bom line PUT, bom line stale 409)

- [x] Steps as Task 4 (unit state-guards RED first, then integration RED → backend → contract/matrix → web → E2E → smoke). Commit `feat(styles,boms): style + BOM-line update endpoints + edit affordances` and push.

### Task 7: Customer-order edit while Draft (variant grid + conflict journey)

**Files:**
- Modify backend: Contracts (+`OrderUpdateRequest` mirroring `OrderCreateRequest` + `int ExpectedRevision`), `OrderService.cs` (+update — Draft-only guard; reuses the create validation suite (buyer exists 404, versions Approved 422, qty/dates field errors) verbatim; audit `ord.order.updated`; outbox `ord.order.master.update.changed.v1`; stale → 409), `Infrastructure` repo (+lines/sizes/schedules replace-set in one SaveAsync), `OrdersController.cs` (+PUT `[RequirePerm("ord.order.edit")]`)
- Modify: `tests/Unit/OrderStateTests.cs` (+Edit-after-Confirm throws), ContractTests, PermissionMatrixTests, `tests/Integration/Modules/Merchandising/OrderEndpointTests.cs` (+5: happy/stale/wrong-state/cross-tenant/line-validation-422)
- Modify web: `lib/actions/orders.ts` (+`updateOrder` — hidden-payload pattern like `createOrder`, conflict → `status:"conflict"` + `currentRevision`), `components/orders/OrderForm.tsx` (+`initial?: OrderDto` seeding all `LineState`/qtys/schedules from the DTO), `app/[lang]/(full)/orders/[id]/edit/page.tsx`, orders detail Edit link gated `can("ord.order.edit") && status==="Draft"`, dicts
- Modify: `tests/E2E/screens.spec.ts` (+2: `order edit journey: grid edits survive save`, `order edit stale revision: 409 banner + refresh link` — uses harness `apiPut` to bump the revision between open and submit), `scripts/smoke.sh` (+2)

- [x] Steps as Task 4. Commit `feat(orders): Draft order update endpoint + edit screen (variant grid)` and push.

### Task 8: Sampling-round edit while Draft

**Files:** mirror Task 4 — `SamplingRoundUpdateRequest(string? Code, Guid StyleVersionId, string RoundType, string? Notes, int ExpectedRevision)`; `SamplingService.cs` update (Draft-only — Sent+ → `InvalidStateProblem`; style version Approved; junk round type → 400 field error, reused from create; audit `smp.round.updated`; outbox `smp.round.update.changed.v1`); `SamplingController.cs` PUT `[RequirePerm("smp.round.edit")]`; `tests/Unit/SamplingStateTests.cs` (+Edit-after-Sent throws); Integration +4 (happy/stale/wrong-state/cross-tenant); ContractTests; PermissionMatrixTests; web `lib/actions/sampling.ts` (+`updateSamplingRound` hidden-payload), `CreateRoundPanel.tsx` (+`initial`), `sampling/[id]/edit/page.tsx`, detail Edit link gated `can("smp.round.edit") && status==="Draft"`, dicts; E2E +1; smoke +2.

- [x] Steps as Task 4. Commit `feat(sampling): Draft sampling-round update endpoint + edit screen` and push.

### Task 9: Production-order edit while Draft

**Files:** mirror Task 4 — `ProductionOrderUpdateRequest(Guid StyleVersionId, Guid? FacilityId, int PlannedQty, DateOnly OrderDate, DateOnly DueDate, int ExpectedRevision)` (code immutable — ruled); `ProductionService.cs` update (Draft-only — Released is final; reuses create gates verbatim: version Approved 422 `STYLE_VERSION_NOT_APPROVED`, zero qty / due-before-order 400 field errors; audit `eng.order.updated`; outbox `eng.order.update.changed.v1`); `ProductionController.cs` PUT `[RequirePerm("eng.order.edit")]` (the reserved perm); `tests/Unit/ProductionStateTests.cs` (+Edit-after-Released throws); Integration +4; ContractTests; PermissionMatrixTests; web `lib/actions/production.ts` (+`updateProductionOrder`), `CreateOrderPanel.tsx` (+`initial`), `production/[id]/edit/page.tsx`, detail Edit link gated `can("eng.order.edit") && status==="Draft"`, dicts; E2E +1; smoke +2.

- [x] Steps as Task 4. Commit `feat(production): Draft production-order update endpoint + edit screen` and push.

### Task 10: Shipment edit while Draft

**Files:** mirror Task 4 — `ShipmentUpdateRequest(Guid CustomerOrderId, Guid? FacilityId, int Cartons, DateOnly ShipmentDate, string? Carrier, string? ConsignmentNo, int ExpectedRevision)` (code immutable — ruled); `ShipmentService.cs` update (Draft-only — Dispatched+ blocked; reuses create gates: customer order Confirmed else 404/422 `ORDER_NOT_CONFIRMED`, cartons/date field errors; audit `shp.shipment.updated`; outbox `shp.shipment.update.changed.v1`); `ShipmentController.cs` PUT `[RequirePerm("shp.shipment.edit")]`; `tests/Unit/ShipmentStateTests.cs` (+Edit-after-Dispatched throws); Integration +4; ContractTests; PermissionMatrixTests; web `lib/actions/shipment.ts` (+`updateShipment`), `CreateShipmentPanel.tsx` (+`initial`), `shipment/[id]/edit/page.tsx`, detail Edit link gated `can("shp.shipment.edit") && status==="Draft"`, dicts; E2E +1; smoke +2.

- [x] Steps as Task 4. Commit `feat(shipment): Draft shipment update endpoint + edit screen` and push.

### Task 11: Wave gate + roadmap

- [x] **Step 1:** Foreground sequential, killing orphaned 3101/5101 listeners first: `dotnet test tests/Unit`, `dotnet test tests/Integration`, `dotnet test tests/Security`, `dotnet test tests/Contract`, then `npm run build`, `npm run lint`, `npm test`, then full `npx playwright test`, then `bash scripts/smoke.sh`.
Expected: all green; record counts (baseline: Unit 66 / Integration 198 / Security 6 / Contract 1 / vitest 18 / E2E 109 / smoke 24).
- [x] **Step 2:** `docs/ROADMAP.md` one-liner (wave landed, counts, rulings: costing edit still deferred R-CST-3, users/facilities out of scope, codes immutable post-create).
- [x] **Step 3:** Commit `docs: form-preservation + editability + searchable-dropdowns wave landed` and push.

## Rulings baked into this plan (executors ledger them as already made)

- Costing sheet/line edit stays deferred (R-CST-3) — the owner's recording keeps it deferred; correction remains "new sheet".
- Users profile edit and facilities edit are out of scope (absent from the owner's missing list; users already have roles/status endpoints, facilities is a read-only stub).
- Business codes are immutable post-create; update forms render them read-only.
- Buyer update replaces contacts only when `contacts` is present in the body.
- Materials edit affordance lives on the list row (no detail page exists).
- The static a11y PAGES list gains the four unswept en `/new` pages; edit pages (fixture-GUID routes) get in-journey `AxeBuilder` checks instead.
- Update endpoints are not idempotent; `[Idempotent]` stays on confirm/approve only.

## Backend + security confirmation — FULL-PROJECT audit (2026-12-08, owner-directed)

Scope confirmed against the FULL project plan (ROADMAP.md waves 0–4 + pilot design spec), not just this wave. Evidence gathered from the working tree at Task-10 HEAD (0325570), all greps cited in the ledger.

**API surface: 57 endpoints / 12 controllers** — audit 1; BOMs 6 (incl. the new line PUT); buyers 4 (incl. PUT); costing 5 (list/get/create/submit/approve — line edit stays R-CST-3-deferred by owner recording); IAM 5 (users CRUD-adjacent + roles/status + roles list); materials 4 (incl. PUT + uoms); orders 6 (incl. PUT + confirm/cancel); org 3 (facilities + public signup); production 5 (incl. PUT + release); sampling 7 (incl. PUT + send/approve/reject); shipment 6 (incl. PUT + dispatch/deliver); styles 5 (incl. PUT + approve). Every module in the pilot design has its full command surface; the seven update endpoints this wave landed cover the owner's complete recorded missing-edit list.

**Security mechanisms (verified in src/Api/Program.cs):** claim-based permission authz (PermissionPolicyProvider + PermissionHandler, :61-62); global rate-limit bucket (PartitionedRateLimiter, :68-76); TenantResolutionMiddleware (:185) + fail-closed TenantScopedDbContext filter; IdempotencyFilter on MVC actions with request-body caching + TTL sweeper (:204-225); scoped IAuditWriter/IOutboxWriter (:118-119) — every mutation writes audit + outbox in one SaveChanges.

**Security/authorization test coverage:** permission catalogue 38 codes ↔ 38 distinct RequirePerm gates on routes ↔ 42 matrix probe rows (allow/deny per route, `PermissionMatrixTests`) + the buyer-manage field-visibility claim test; Security suite 6 (TenantGuardTests 4 incl. cross-tenant guards + revision conflicts, SignupSecurityTests 2); duplicate-race sweep 3; building-block sweeps: audit endpoint 7, audit 1, idempotency 6 + TTL sweeper 1, outbox 3. Every new route this wave landed with its matrix row the same commit (style.edit + eng.order.edit catalogue-only pins retired when their routes arrived).

**Backend = 100% of the full plan's pilot scope.** Explicitly deferred beyond pilot (owner recordings — planned absences, not gaps): onboarding admin console / invites / email verification; CI pipeline + nightly k6; per-tenant locale negotiation; seed password rotation (deploy-gated); R-CST-3 costing line edit; R-ENG-1 BOM snapshot; R-SHP-1 carton/line detail; facility-level scoping (production-backend plan, Review Focus 5; documented on both controllers).

Execution note: Tasks 9–10 + this audit executed per the owner's mid-wave direction via Opus 5.5 subagents (implementer + reviewer per task), controller coordinating.
