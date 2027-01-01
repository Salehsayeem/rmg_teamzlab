# Backend design for the knowledge features (2027-01-01)

Living design for the backend-first execution agreed with the owner (decisions and wave order: `docs/superpowers/plans/2027-01-01-rmg-knowledge-adoption.md`, section 8). Part A holds the decisions every wave shares; Part B holds one section per wave and is extended as waves are designed. Every table, checklist and limit marked with an idea ID comes from `docs/knowledge/rmg-knowledge-base.md`.

## Part A — shared decisions

### A1. Modules and routes

| Area | Module | Route prefix | Waves |
|---|---|---|---|
| Reference data and glossary | new `Rmg.Modules.ReferenceData` | `/api/v1/ref` | B1 |
| Product specification (buyer guideline, fabric spec, trims, size chart, construction) | existing Merchandising and ProductEngineering, extended | `/api/v1/ord`, `/api/v1/pdm` | B1 |
| Material receipts and lots | new `Rmg.Modules.Store` | `/api/v1/sto` | B2 |
| Inspections, defect catalogue, test reports, non-conformance, needle control, quality checklists and KPIs | new `Rmg.Modules.Quality` | `/api/v1/qlt` | B2, B3 |
| Machines, lines, capacity, planning, WIP, 5S, machine care | existing Production, extended | `/api/v1/eng` | B4 |
| Facility profile, safety and labour registers, audits, environment | new `Rmg.Modules.Compliance` | `/api/v1/cmp` | B5 |
| Order cancellation | existing Merchandising, extended | `/api/v1/ord` | B5 |
| Export/import compliance, trade documents, subcontracting | new `Rmg.Modules.Trade` | `/api/v1/trd` | B6 |

### A2. Rules every wave follows

- **House rules unchanged**: envelope `{data, meta}`, problem+json with stable codes, `[RequirePerm]`, keyset pagination, tenant scoping through the filtered context, audit + outbox per mutation in the same SaveChanges, forward-only migrations, no new dependencies, no cross-module navigations (another module's row is referenced by id and checked with raw SQL).
- **Document numbers**: every new record that carries a number (receipt, inspection, test report, non-conformance, audit, licence …) takes an optional code from the code generator built in wave B0. Each wave adds its prefix keys to `codeGeneration.prefixes`; blank code with auto-generation off stays a 400.
- **Specification documents** (size chart, trim card, labels, components, operation bulletin, buyer guideline) are saved as a whole with `expectedRevision`; a stale revision is a 409 `*_REVISION_CONFLICT`. They are editable only while their parent is still open (style version not approved, buyer always); after that they are read-only and a change needs a new version.
- **Reference data** has two layers: global defaults (read-only, seeded from JSON files in the module, upgradeable) and tenant items (additions, edits by code, or `archived` to hide a default). Reads merge both. No per-tenant backfill is ever needed.
- **Bangla labels** from the knowledge base carry `bnVerified: false` until a native reviewer signs them off (owner decision D4); the API returns the flag and nothing prints an unverified term as final copy without it.
- **Checklists** are owned by the module that uses them (quality checklists in Quality, audits in Compliance, 5S in Production). Their item lists are reference lists with the key prefix `checklist.`; filled instances are module tables.
- **Numbers copied from training material** (AQL tables, tolerances, shrinkage and scoring limits) are seeded defaults, overridable per buyer through the buyer quality guideline (P1); the buyer's value wins.
- **Permissions** are named `<module>.<thing>.<action>` and added to the catalogue with the additive seed upgrade; every new permission gets permission-matrix rows.
- **Less code; SOLID where it pays (owner's order, `ponytail`)**: one mechanism for every repeated shape — one document table with a validator per kind, one checklist implementation with a template per kind, one register entry with a definition per register — instead of a copy per feature. A new kind is a new small validator or a definition, never a new endpoint set.

### A3. "Tested" for a backend wave

Unit, Contract, Security and Integration suites green; OpenAPI snapshot regenerated; a smoke probe for every new endpoint; permission-matrix rows for every new permission; a RED test seen failing for every behaviour change; the full gate (including web build and E2E) green once on the integrated tree before the wave merges to `main`.

## Part B — wave designs

### B1 — Product foundations (K1, P1, P2, P3, P4, P5)

**Reference data module (K1)**

- Tables: `ref_default_item` (global: `list_key`, `code`, `label` jsonb, `sort_order`, `extras` jsonb) and `ref_item` (tenant-scoped: `list_key`, `code`, `label` jsonb `{en, bn, fr, es}`, `sort_order`, `archived`, `overrides_code` — the default an item edits or hides, empty for an addition — `extras` jsonb, revision token). There is no list table: a list is its key, and its display name comes from the web dictionaries.
- The glossary and the help texts are reference lists too, not separate things: list `glossary` (label = the term; `extras` = `meaningEn`, `meaningBn`, `topic`) and list `help-topics` (`extras` = `bodyEn`, `bodyBn`). One table pair, one endpoint set and one set of tests and smoke probes serve lists, glossary and help.
- Seeding: an idempotent `ReferenceSeeder` runs at startup in every environment and upserts defaults from one JSON file per list under `src/Modules/ReferenceData/Seed/Lists/`, keyed by stable codes. It never touches tenant rows.
- Seed file contract: `Seed/Lists/<list-key>.json` is `{"key": "<list-key>", "items": [{"code", "label": {"en", "bn"}, "extras": {}, "source": "<idea IDs>"}]}` — `code` is lower-kebab-case, unique in its list and never renamed after release; `label.en` is required and `label.bn` only where the source has Bangla; `source` is traceability for people and is not stored.
- Endpoints: `GET /ref/lists`; `GET /ref/lists/{key}/items?q=&cursor=&pageSize=` (merged layers); `POST /ref/lists/{key}/items` and `PUT /ref/items/{id}`.
- Permissions: `ref.read` seeded to every role; `ref.manage` for Admin.
- Seeded lists (idea IDs give the content): product categories (GA-1), garment types (GA-5), garment parts (GA-7…12), points of measure (GA-15, GA-16), measurement methods (GA-14), factory sections (GM-1…4), sample types (DQ-32…38), fabric types (MT-1), yarn types (MT-2), trims and accessory classes (MT-19…21, GM-12), label types (GM-17), wash types (DQ-68), stitch and seam classes (GA-25…27), machine types (GA-23, GA-24, GM-32), packing methods (DQ-77), defect classes (PS-32), organisations (CSR-42), export markets (CSR-44, FD-40), AQL levels (for P1), size-tolerance defaults (for P5), the `glossary` (the `4. Glossary` section of every document in the knowledge base) and `help-topics` (the K1 idea IDs that no list above uses).
- Search `q` matches code and every label, case-insensitive, with LIKE wildcards escaped; maximum length 100. `shortcut:` the glossary meaning text is not searched — upgrade when a user cannot find a term by its meaning.

**Buyer quality guideline (P1, Merchandising)**

- `buyer_quality_guideline` (one per buyer): AQL defaults per defect class and inspection level, a checklist of requirement items (`text`, `required`), `codeOfConductAcceptedOn`, notes, revision token.
- Documents are part of the same document, not a second table: `documents: [{type, name, referenceNumber, issuedOn, expiresOn, link}]` (`quality_manual`, `code_of_conduct`, `agreement`, `other`; the link is metadata only — file storage arrives with the infrastructure wave).
- Endpoints: `GET/PUT /ord/buyers/{id}/quality-guideline` — one whole-replace document, so there is no document table, no document endpoints and no separate permissions.
- Rules: reads with `ord.buyer.read`, writes with `ord.buyer.manage`; AQL values must be one of the standard levels (seeded reference list `aql-levels`) → 400 otherwise; expiry dates optional but issued ≤ expired.
- Content: DQ-22, DQ-23, DF-19, FI-5, TH-24, TH-45, TH-63, AS-19.

**Product and material specification (P2, P3, P4, P5, ProductEngineering)**

- `material` gains: `category` (`fabric`, `trims`, `accessory`, `other`), `class_code` (reference list by category: fabric types, trims or accessory classes), `composition`, `gsm`, `width_cm`, `shrinkage_allowance_pct`, `colour`. Validated on create and update.
- `style` gains: `product_category`, `garment_type`, `construction_summary`, `care_instructions` (wash types from the reference list, care notes). No new endpoint: the new fields go into the existing material and style create and update requests, so the callers, tests and smoke probes that already exist keep working. A separate endpoint is added only where the existing request is locked in a state in which the spec must stay editable — and the report says so.
- Per style version, ONE document mechanism instead of five: table `style_version_document` (`style_version_id`, `kind`, `payload` jsonb, `status`, revision token) with five kinds. One endpoint pair, `GET/PUT /pdm/style-versions/{id}/documents/{kind}`, saves all five as a whole; one small validator per kind implements one `ISpecDocumentValidator` interface, so a new kind is a new validator class and no new endpoint or table. Content:
  - **size-chart** (P5) — base size, measurement method, and per point of measure the `{target, tolerancePlus, toleranceMinus}` of each size (GA-14…17, FI-23, TH-42; the 24 points of measure in D10). Tolerance defaults by fabric type are the reference list `size-tolerance-defaults`.
  - **trim-card** (P3) — lines of material and approved-sample reference; `status` Draft → Approved through `POST /pdm/style-versions/{id}/documents/trim-card/approve`, gated by `pdm.style.approve`, maker-checker against the last editor (MT-22).
  - **labels** (P3) — label type, content, origin, placement, size values (DF-16, DF-17, GM-17…19, MT-26, MT-27, FI-14).
  - **components** (P4) — part, quantity, fabric / interlining / lining flag (GA-7…13, GM-48, GM-53, GM-56).
  - **operation-bulletin** (P4) — sequence number, part, operation, machine type, seam and stitch class, stitch density, top-stitch allowance (GA-45, GM-49…60).
- Rules: reads with `pdm.style.read`; writes with `pdm.style.edit`; all five documents become read-only once the version is approved (422 `STYLE_VERSION_NOT_APPROVED` is for production — here use the module's existing "not editable in this state" code or add one in the same style).
