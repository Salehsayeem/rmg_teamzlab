# Sampling Backend (SMP) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Land the sampling module's full API — sample rounds against approved style versions with buyer-approval gates — backend-only (owner ordering: all backend APIs before any frontend).

**Architecture:** New module `Rmg.Modules.Sampling` mirroring Costing's slice shape exactly: one aggregate `SamplingRound` + `sampling_round` table (public schema), Draft → Sent → Approved | Rejected (final), raw cross-module reads (style version), audit + outbox per command, additive permissions (25 → 29), demo seed SMP-001. No web screens in this wave (frontend comes later, 1-by-1, after all backends).

**Tech Stack:** .NET 11 / EF Core 10 + Npgsql 10.0.3 / xUnit. No new dependencies.

**Spec:** the coding-spec docx has NO sampling volume (verified 2026-11-30) — this module extends the spec per FND-029's "validate with factory workflows". House patterns to copy: the Costing slice (`CostingService`/`CostingController`/`CostingEndpointTests`) plus `StyleEndpointTests` (maker-checker approve).

## Binding rulings (ledger these on execution)

- **R-SMP-1 scope:** sampling = sample rounds for a style version. Round types: Proto, Fit, SizeSet, PreProduction, Shipment. One aggregate, no line children.
- **R-SMP-2 names:** routes `/api/v1/smp/sampling-rounds`; table `sampling_round` (public); event `smp.sampling.round.changed.v1`; audit entityType `smp.sampling_round`, commands `smp.sampling.create|send|approve|reject`.
- **R-SMP-3 state machine:** Draft → Sent (send = dispatched to buyer) → Approved | Rejected, both final. Reject requires a reason. No revision-request state — a revision is a NEW round row referencing the same version. Rejected/Approved rounds are immutable.
- **R-SMP-4 permissions:** 4 new codes → catalogue 25 → 29: `smp.round.read/create/edit/approve`. Grants: Merchandiser += read/create/edit; Approver += read/approve. Send gated by `smp.round.edit` (the preparer dispatches).
- **R-SMP-5 gates:** send/approve require the style version Approved (same prerequisite as costing — you sample an approved design); approve/reject are maker-checker-guarded (creator cannot decide own round when the tenant flag is on) and NOT revision-guarded (decisions don't collide like money moments; xmin backstop only).
- **R-SMP-6 demo seed:** `DemoSamplingSeedAsync` — SMP-001 (Fit round, Sent) against STY-001 v1, own guard + soft skips, boot call guarded on the sampling migration id.
- **R-SMP-7 wire shape:** `roundType` binds as `string` validated against the enum (junk → VALIDATION_FAILED per-field), the materialId lesson does not apply (no nullable Guids in the contract) — but the regression test STILL mirrors the client wire shape (roundType/decision fields as the form will send them).

## Global Constraints

- Identical to the costing plan's Global Constraints (net11.0 pins, EF10/Npgsql 10.0.3, envelope, money/UTC/tenant_id rules, single public schema, TDD, Conventional Commits + `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>`, backend-first ordering).

## Review Focus

1. **Round code race** — concurrent creates, same code → one clean `SMP_ROUND_CODE_TAKEN`, never 500 (23505 → house problem, `DuplicateRaceTests`-style pin).
2. **Decision-after-decision** — approve after Approved / reject after Rejected / send after Sent → `INVALID_STATE`, no partial write.
3. **Reject reason required** — reject without a reason → VALIDATION_FAILED field error (a rejection without a reason is useless to a merchandiser).
4. **Cross-tenant round id** — rival tenant's round id → 404 problem+json, indistinguishable.
5. **TenantScopedDbContext filter block** — the sampling entities MUST get their additive filter block or reads silently vanish (costing ledger lesson) — reviewer verifies the block exists.

---

### Task 1: Sampling domain + unit tests

**Files:** Create `src/Modules/Sampling/{Domain/SamplingRound.cs, Contracts/SmpDtos.cs, Contracts/ISamplingApi.cs}`; Test `tests/Unit/SamplingStateTests.cs`.

**Interfaces (produces):** `SamplingRound : TenantEntity` — Code, StyleVersionId, RoundType string, Status ("Draft"), RequestedAtUtc (set at create), SentAtUtc?, DecisionAtUtc?, Notes?, RejectReason?; methods `Send(actor, DateTime now)` (Draft only → InvalidStateProblem; sets SentAtUtc), `Approve(actor, now)` (Sent only; sets DecisionAtUtc), `Reject(actor, reason, now)` (Sent only; reason required → `ValidationProblem`-shaped guard at the service, entity throws `BusinessRuleProblem("REJECT_REASON_REQUIRED")` backstop). DTOs: `SamplingRoundCreateRequest(string? Code, Guid StyleVersionId, string? RoundType, string? Notes)`, `SamplingRoundRejectRequest(string? Reason)`, `SamplingRoundDto(Id, Code, StyleVersionId, RoundType, Status, Revision, RequestedAtUtc, SentAtUtc?, DecisionAtUtc?, Notes?, RejectReason?)`.

- [x] **Step 1:** Failing `tests/Unit/SamplingStateTests.cs` — state table: Draft→Send ok; Sent→Send throws InvalidStateProblem; Sent→Approve ok; Sent→Reject ok; Approved/Rejected → any move throws; Reject without reason throws BusinessRuleProblem (and stays Sent).
- [x] **Step 2:** Run → FAIL (types missing). Watch.
- [x] **Step 3:** Implement entity + DTOs + API interface.
- [x] **Step 4:** Run → PASS.
- [x] **Step 5:** Commit `feat(sampling): sampling round domain and state machine`. (c3ab5a1; full unit suite 51/51)

### Task 2: Tables, module plumbing, full command surface

**Files:** Create module Infrastructure (`SamplingConfigurations.cs`, `SamplingRepository.cs`, `SamplingConfig.cs`), Application (`SamplingService.cs` with `ISamplingRepository`), `src/Api/Controllers/SamplingController.cs`; Modify `RmgDbContext.cs`, `Database.csproj`, `Api.csproj`, `Program.cs` (+AddSamplingApi), `Seeder.cs` (4 catalogue rows + grants + `DemoSamplingSeedAsync`), `DbReset.cs` (whitelist += sampling_round), `TenantScopedDbContext.cs` (+filter block); Migrations: scaffold `SamplingTables` + hand-written `99991231235961_004_SamplingFks` (composite FK round→style_version); Tests: `tests/Integration/Modules/Sampling/SamplingEndpointTests.cs` (lifecycle, validations, guards, race, cross-tenant, pagination, demo seed), `PermissionMatrixTests.cs` (+4 probes, read-sweep, write-chain), `SeedGrantsTests.cs` + `HarnessTests.cs` (25→29), `ContractTests.cs` (+paths, snapshot regen), `DuplicateRaceTests`-equivalent inside SamplingEndpointTests.

**Interfaces:** mirror `CostingService`/`CostingRepository`/`CostingController` exactly (change-set-only repo, raw-SQL style-version status read, maker-checker raw read, 23505 → `SMP_ROUND_CODE_TAKEN`, keyset page on code, validation order shape → roundType/notes → duplicate code → version 404/STYLE_VERSION_NOT_APPROVED). Reject requires a non-empty reason (400 VALIDATION_FAILED field `reason`); approve/reject maker-checker-guarded; `[Idempotent]` NOT used (decisions are xmin-guarded only — R-SMP-5).

- [ ] **Step 1:** Failing integration tests (12): `SamplingLifecycle_Create_Send_Approve`, `SamplingLifecycle_Create_Send_Reject`, `Send_Twice_422_INVALID_STATE`, `Reject_WithoutReason_400`, `Approve_WithoutPerm_403` (merchandiser-shaped role), `Approve_MakerChecker_422` (flag flip after create+send), `Create_DraftVersion_422_STYLE_VERSION_NOT_APPROVED`, `Create_UnknownVersion_404` (problem+json), `Create_BadRoundType_400`, `Create_DuplicateCode_422`, `Concurrent_Creates_SameCode_Loser_Gets_House_4xx`, `CrossTenant_SamplingRoundId_404`, `List_Pagination_Cursor` (fixtures sorting before SMP-001), `DemoSeed_ProducesSmp001`.
- [ ] **Step 2:** Run → FAIL (routes missing). Watch.
- [ ] **Step 3:** Implement module + wiring + migrations + seeder + pins + matrix probes + contract paths + snapshot regen.
- [ ] **Step 4:** `dotnet test` all four projects → PASS.
- [x] **Step 5:** Commit `feat(sampling): sampling rounds — module, API surface, permissions, demo SMP-001`.

### Task 3: Gate + docs + push

- [ ] **Step 1:** Full gate: 4 suites + web build/lint + vitest + E2E + smoke (web untouched — E2E confirms no regression). (Unit/Contract/Security green; Integration running)
- [ ] **Step 2:** ROADMAP status + plan checkboxes; commit `docs(roadmap): sampling backend landed` and push.

## Review Focus pins → tests

1. Race → `Concurrent_Creates_SameCode_Loser_Gets_House_4xx` (Task 2).
2. Decision-after-decision → `Send_Twice_422_INVALID_STATE` + state table (Tasks 1–2).
3. Reject reason → `Reject_WithoutReason_400` + entity backstop unit (Task 1).
4. Cross-tenant → `CrossTenant_SamplingRoundId_404` (Task 2).
5. Filter block → reviewer check + `List_Pagination_Cursor` would return empty without it (Task 2).
