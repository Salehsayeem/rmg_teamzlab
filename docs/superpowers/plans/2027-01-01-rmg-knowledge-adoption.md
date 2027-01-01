# Knowledge gap analysis — what the captured knowledge has and the app does not (2027-01-01)

**For discussion with the owner.** Priorities are my recommendation, not a decision. Source: `docs/knowledge/rmg-knowledge-base.md` (twelve documents, idea IDs in its Part B). Every captured idea belongs to exactly one feature below; the appendix lists the IDs per feature and a script checks that nothing is left out.

## 1. How the priorities were set

- **High** — without it the order-to-shipment flow is not correct or complete for a real factory; or it is a foundation other features need; or it is cheap and directly serves people who do not come from garment manufacturing.
- **Medium** — clearly valuable, but it depends on a High item, or it serves one role or one department, or it belongs to a part of the business (factory floor, trade desk) the pilot does not cover yet.
- **Low** — reference information, a narrow case, an external integration, or a different product.

Size is in slices, where a slice is one gated wave (backend + web + tests in four languages): **S** 1–2, **M** 3–5, **L** 6–10.

## 2. What the knowledge confirms the system already has

| The app today | The knowledge confirms it, and shows where it stops short |
|---|---|
| Buyers with contacts | No buyer quality guideline, code of conduct or buyer QC contact (P1) |
| Styles, versions, variant matrix with sizes and colours, BOM | No size chart or tolerances (P5), no fabric specification (P2), trims as plain materials (P3), no construction or operation list (P4) |
| Costing sheets | No material receipts to price against (S1), no wastage or capacity inputs (M5, M6) |
| Sampling rounds with a type and send / approve / reject | No sample checklist, test reports, or link from approval to production start (Q1, Q2) |
| Customer orders with a variant grid and delivery schedules | No suspension or cancellation record (T3) |
| Production orders with planned quantity, due date, facility | No inspection plan, checkpoints, bundles, lines or capacity (Q4, M5, M6) |
| Shipments with cartons and consignment number; pack list written but unverified | No final inspection before dispatch (Q5), no packing checks (M1) |
| Facilities (read-only list), users, roles, audit, settings, search, tutorial | No facility profile, licences, safety or labour records (C1–C3) |

## 3. High priority — 15 features

| # | Feature | What it adds | Why high | Size |
|---|---|---|---|---|
| K1 | Reference data, glossary and plain-language help | Tenant-editable reference lists with seeded defaults; a four-language glossary; help texts (QC vs QA, AQL in five steps, inspection stages, defect classes, 5S) | Cheapest feature; non-RMG users need the words; every later screen reuses the lists | S |
| P1 | Buyer quality guideline and requirements | The buyer's quality manual checklist, buyer-specific AQL and rules, code of conduct, contact roles, disputes | Every quality rule defers to the buyer's manual; buyers already exist | S |
| P2 | Fabric and material specification | Product category, woven / knit / fully fashioned, fabric types, composition, GSM, width, shrinkage, colour | Costing, the BOM and every inspection depend on it; materials already exist | M |
| P3 | Trims, accessories and labels | Thread, zipper, button, elastic, interlining, label classes with tests and size rules; care and wash types | BOM correctness, and wrong labels are a common shipment failure | M |
| P5 | Size chart and measurement specification | Points of measure with target and tolerance per size, measurement method and templates | Nothing can be measured without it; sizes already exist on variants | M |
| S1 | Material receipts, lots and rolls | A delivery recorded against booking sheet, invoice and packing list, with lots, rolls, shade lots, bins and a stock ledger | Nothing records a delivery today; prerequisite of S2 and S3 | L |
| S2 | Incoming fabric inspection (4-point system) | Scoring, points formula, grade thresholds, automatic roll rejection, machine setup, shade band, GSM check, report, re-inspection | The most described inspection in the sources; stops bad fabric before cutting | M |
| S3 | Incoming trims and accessories inspection | Per-trim checklists, barcode scan test, the "more than 1 % defective fails the lot" rule | Prevents line stoppages and rework | M |
| Q1 | Test reports and lab tests | Shrinkage (limits by fabric), colour fastness, tensile, GSM, ecological tests, lab conditions, wash and ISIR forms | Sample approval and pattern adjustment depend on test results | M |
| Q2 | Sample types, sample checklist and release gate | Sample purposes, the 29-point sample checklist, approval chain, and "bulk sewing waits for sample approval" | Links the existing sampling rounds to production start | M |
| Q3 | Defect catalogue | Fabric, trims, garment, knitting and packaging defects with class, causes, remedies, bilingual names | Shared by every inspection, KPI and report | M |
| Q4 | Inspection plan and in-process inspection | Stages per production order with default sampling and AQL: cut-panel, pre-production, in-line, during production, print check; bundle control | Quality is made in process, not only at the end | L |
| Q5 | Final inspection per AQL | AQL data and sampling calculator, measurement sheet, defect tally with automatic result, double sampling, 100 % mode, printable report, buyer QC shipment gate | The buyer's shipment gate and the most cited record in the sources | L |
| Q6 | Non-conformance and corrective action | Marking and rework loop, corrective suggestions, root-cause tools (fishbone, 4M, 5 Whys, Pareto), follow-up, supplier claim | Findings without follow-up change nothing | M |
| Q7 | Needle and metal control | Needle registry and issue authorisation, broken-needle flow and records, detection equipment, metal detection at final inspection | One broken needle in a garment can reject a shipment | M |

## 4. Medium priority — 19 features

| # | Feature | What it adds | Why medium | Size |
|---|---|---|---|---|
| P4 | Garment construction and operation bulletin | Parts, stitch and seam classes, which machine and operation for which part, per product category | Reference for P5 and M5; the app does not plan operations yet | M |
| M1 | Packing QC and carton checks | 20-item packing checklist with approval gates, carton master data, moisture, printing and counting checks, hanger specification, assortment | Depends on Q3 and the pack list; narrow stage | M |
| M2 | Finishing QC | Thread trimming, checking, pressing, folding checklist; approved-sample board | Narrow stage | S |
| M3 | Quality forms and records store | Catalogue of quality forms per process step; searchable quality records | Depends on Q4 and Q5 | S |
| M4 | Quality roles, QC equipment and notifications | QC inspector, QA manager, final-inspection team; equipment master; result notifications | Depends on the quality records | S |
| M5 | Machine and line master, capacity | Machine types per product category, speeds, machine count as capacity, pieces per person per day, work-room capacity | Factory-floor planning; a new product area | M |
| M6 | Production planning and WIP | Material-to-capacity alignment, line balancing, changeover log, WIP board, lead-time milestones, bundle tags, wastage rates | A new product area; depends on M5 | L |
| M7 | 5S and workplace organisation | 5S steps and rules, red-tag procedure, cleaning schedules, line boards, style change-over clearance | Factory floor; cheap but self-contained | M |
| M8 | Machine care and maintenance | Daily care, lubrication schedule, needle fitting, tools and spares | Factory floor | S |
| M9 | KPIs and analytics | Quality KPIs (DHU, rejection), the seven QC tools, output benchmarks, monthly loss review | Depends on Q3–Q5 for data | M |
| C1 | Facility profile, licences and certificates | Building and location, activity list, environmental clearance tracker, licences with expiry, certifications, group structure, zone and bonded status | Compliance is a different user than the pilot; becomes high if compliance is in scope | M |
| C2 | Occupational safety and health registers | Hazards, incidents, PPE, fire drills, machine guarding, equipment examiners, first aid, water, toilets, lighting, ventilation | Same; large | L |
| C3 | Labour and worker welfare records | Worker master, minimum-age guard, maternity, hours, leave, grievance log, welfare programmes, training records | Same; needs an HR data decision (personal data) | L |
| C4 | Audit programme, policies and QA management | Self-assessment checklists, buyer audits, inspector orders, development plans, quality policy, QA programme | Same | M |
| C5 | Environment and sustainability | Energy, water, waste logs, chemical restrictions, green assets, Higg FEM, impact KPIs | Same; reporting-heavy | M |
| T1 | Export and import compliance | Bonded-warehouse rules, import approval against export orders, back-to-back LC, HS code and utilisation declaration, duty-free linkage, import limits | A trade desk's job; becomes high if export documentation belongs in this product | L |
| T2 | Trade documents and commercial records | Purchase-order contract fields, trade document register, export financing, shipment exception log | Same | M |
| T3 | Order suspension, cancellation and cancelled stock | Records a suspended or cancelled order and the stock it leaves | Needs a ruling: confirmed orders are final today | S |
| T4 | Subcontracting and make-or-buy | Subcontracting approval, outsourcing counterparties, in-house flags | Depends on S1 and the buyer record | M |

## 5. Low priority — 6 features

| # | Feature | What it adds | Why low | Size |
|---|---|---|---|---|
| L1 | Tariff and market intelligence | Tariff schedules, US-content exemption, fibre and destination shares, benchmarks, trade fairs, LDC graduation | Reference information; changes with trade policy | M |
| L2 | Incentives and support programmes | Tax holidays, fiscal and non-fiscal incentives, SME support | Reference information | S |
| L3 | Training and competency library | Job sheets, self-check quizzes, competency reviews, operator and supplier training modules | An LMS, a different product; M7 and C3 carry the records that matter | M |
| L4 | Supplier collaboration | Strategic supplier agreements, collaborative purchasing, shared colour and fabric library | Needs a supplier portal | M |
| L5 | Machine-level extras and integrations | Machine parts and tools, sewing practice, CAD and pattern grading, design software attachments, IoT integrations, virtual sampling | External integrations and reference detail | M |
| L6 | Out-of-scope candidates | B2C sales channel, brand-protection checklist, destruction of leftovers | Different product | S |

## 6. Suggested order (to discuss)

1. **Foundations first:** K1 → P1, P2, P3, P5. Small, no new transactions, and every later feature reads from them.
2. **Store and tests:** S1 → S2, S3, Q1.
3. **Quality core:** Q3 → Q2 → Q4 → Q5 → Q6 → Q7.
4. **Then choose:** factory floor (M5–M8, P4), compliance (C1–C5) or trade (T1–T4) — whichever the owner wants in this product.
5. Low items stay out until asked for.

Before any of it, the parked batch (tutorial, search, backend fixes, pack list, BOM snapshot and six half-finished lanes) must be verified and merged; that work has started.

## 7. Questions for the owner

1. **Product boundary.** Is this app for the merchandising office only, or also for the factory floor and its compliance (Q4, M5–M8, C1–C5)? That decides about half of the Medium list.
2. **The High list.** Do you agree with all fifteen? The ones I would defer first if you want a smaller start: Q7, S3 (right after S2) and P5.
3. **Trade compliance (T1).** Should export and import documentation live in this product? If yes it moves to High.
4. **Two rulings.** T3 touches the earlier "confirmed orders are final" decision. And the restored Bangla terms need a native check before they reach the Bangla UI.

## Appendix — idea IDs per feature

Generated from the digests; one idea belongs to exactly one feature.
| Feature | Priority | Ideas | Idea IDs |
|---|---|---|---|
| K1 Reference data, glossary and plain-language help | High | 38 | CSR-38 CSR-39 CSR-40 CSR-42 CSR-44 DF-37 DF-38 DQ-30 FD-17 FD-40 FD-41 FD-45 FI-38 FI-39 FI-40 GA-1 GA-5 GA-22 GA-27 GM-1 GM-2 GM-3 GM-4 GM-40 GM-47 GM-55 GM-60 PS-29 QA-1 QA-2 QA-3 QA-4 QA-8 QA-9 QA-59 QA-62 QA-75 TH-12 |
| P1 Buyer quality guideline and requirements | High | 11 | AS-19 CSR-3 DF-19 DQ-22 DQ-23 FI-5 MT-17 TH-3 TH-24 TH-45 TH-63 |
| P2 Fabric and material specification | High | 12 | AS-8 AS-56 DQ-20 GA-2 GA-3 GA-18 GM-11 GM-13 MT-1 MT-2 MT-3 TH-41 |
| P3 Trims, accessories and labels | High | 27 | DF-11 DF-16 DF-17 DF-30 DF-31 DQ-6 DQ-7 DQ-68 FI-14 GA-13 GM-12 GM-14 GM-15 GM-16 GM-17 GM-18 GM-19 GM-21 GM-22 MT-18 MT-19 MT-20 MT-21 MT-22 MT-26 MT-36 TH-21 |
| P5 Size chart and measurement specification | High | 6 | FI-23 GA-14 GA-15 GA-16 GA-17 TH-42 |
| S1 Material receipts, lots and rolls | High | 10 | DQ-1 DQ-2 DQ-3 DQ-4 DQ-14 DQ-17 DQ-18 DQ-19 DQ-26 QA-54 |
| S2 Incoming fabric inspection (4-point system) | High | 32 | DF-2 DF-3 DF-4 DF-5 DF-6 DF-7 DF-8 DF-15 DF-23 DF-35 DF-43 DQ-5 DQ-15 DQ-16 DQ-21 DQ-29 MT-6 MT-7 MT-8 MT-9 MT-10 MT-11 MT-12 MT-13 MT-14 MT-16 MT-41 MT-42 QA-15 QA-25 QA-26 TH-43 |
| S3 Incoming trims and accessories inspection | High | 20 | DF-12 DF-14 DQ-8 DQ-9 DQ-10 DQ-11 DQ-12 DQ-13 DQ-28 MT-23 MT-25 MT-27 MT-28 MT-29 MT-30 MT-43 QA-16 QA-18 QA-19 QA-21 |
| Q1 Test reports and lab tests | High | 20 | DF-27 DQ-39 DQ-40 DQ-41 DQ-45 FI-21 FI-22 MT-15 QA-10 QA-11 QA-12 QA-17 QA-33 QA-34 QA-35 QA-36 QA-64 QA-67 QA-70 TH-40 |
| Q2 Sample types, sample checklist and release gate | High | 16 | DF-28 DQ-32 DQ-33 DQ-34 DQ-35 DQ-36 DQ-37 DQ-38 DQ-43 DQ-44 DQ-46 DQ-47 DQ-72 FI-13 TH-27 TH-28 |
| Q3 Defect catalogue | High | 21 | DF-1 DF-9 DF-10 DF-13 DF-18 DF-20 DF-21 DF-22 DF-24 DF-25 DF-36 DF-39 DQ-57 DQ-62 FI-4 MT-4 MT-5 MT-32 MT-46 PS-32 TH-44 |
| Q4 Inspection plan and in-process inspection | High | 38 | DF-26 DF-33 DQ-24 DQ-51 DQ-52 DQ-53 DQ-55 DQ-56 DQ-58 DQ-60 DQ-61 DQ-63 DQ-66 DQ-79 FI-6 FI-7 FI-20 FI-33 FI-35 MT-35 MT-45 QA-13 QA-14 QA-24 QA-41 QA-42 QA-43 QA-44 QA-45 QA-46 QA-47 QA-48 TH-23 TH-25 TH-31 TH-33 TH-34 TH-70 |
| Q5 Final inspection per AQL | High | 25 | DF-45 DQ-78 DQ-80 DQ-81 DQ-84 FI-1 FI-2 FI-3 FI-8 FI-9 FI-10 FI-11 FI-12 FI-17 FI-34 FI-42 FI-44 FI-45 MT-24 QA-23 TH-35 TH-36 TH-37 TH-39 TH-47 |
| Q6 Non-conformance and corrective action | High | 15 | DF-44 DQ-65 DQ-82 FI-18 FI-19 PS-34 PS-35 PS-36 PS-37 PS-38 PS-39 PS-40 QA-22 QA-28 TH-29 |
| Q7 Needle and metal control (product safety) | High | 19 | DQ-59 PS-17 PS-18 PS-19 PS-20 PS-21 PS-22 PS-23 PS-24 PS-25 PS-26 PS-27 PS-28 PS-30 QA-37 QA-38 QA-58 QA-68 TH-26 |
| P4 Garment construction and operation bulletin | Medium | 36 | GA-4 GA-6 GA-7 GA-8 GA-9 GA-10 GA-11 GA-12 GA-25 GA-26 GA-31 GA-33 GA-35 GA-37 GA-38 GA-39 GA-40 GA-41 GA-43 GA-45 GA-51 GM-39 GM-48 GM-49 GM-50 GM-52 GM-53 GM-54 GM-56 GM-57 GM-58 GM-59 MT-31 MT-33 QA-20 QA-56 |
| M1 Packing QC and carton checks | Medium | 15 | DF-32 DF-34 DQ-75 DQ-76 DQ-77 DQ-83 FI-15 FI-26 FI-27 FI-28 FI-29 FI-30 FI-32 QA-50 TH-38 |
| M2 Finishing and wash QC | Medium | 11 | DQ-67 DQ-69 DQ-70 DQ-71 DQ-73 DQ-74 FI-24 FI-25 GM-61 QA-49 QA-57 |
| M3 Quality forms and records store | Medium | 2 | FI-36 FI-43 |
| M4 Quality roles, QC equipment and notifications | Medium | 20 | AS-29 DF-29 DF-40 DF-41 DF-42 DQ-25 DQ-31 DQ-54 DQ-88 FI-16 FI-41 FI-46 MT-44 QA-39 QA-40 QA-53 QA-65 QA-66 QA-69 TH-46 |
| M5 Machine and line master, capacity | Medium | 21 | AS-27 AS-66 FD-24 GA-23 GA-24 GA-28 GA-29 GA-30 GA-32 GA-34 GA-36 GA-42 GA-44 GA-46 GM-32 GM-33 MT-34 TH-16 TH-20 TH-22 TH-71 |
| M6 Production planning and WIP | Medium | 15 | AS-28 AS-30 AS-31 AS-33 AS-42 AS-76 DQ-48 DQ-49 DQ-50 FD-44 GM-51 QA-51 QA-52 QA-55 TH-57 |
| M7 5S and workplace organisation | Medium | 16 | FD-18 GM-43 PS-1 PS-2 PS-3 PS-4 PS-5 PS-6 PS-7 PS-8 PS-10 PS-11 PS-12 PS-13 PS-14 PS-16 |
| M8 Machine care and maintenance | Medium | 6 | GM-26 GM-35 GM-41 GM-42 PS-9 PS-31 |
| M9 KPIs and analytics | Medium | 8 | AS-44 AS-82 DQ-64 FI-37 PS-33 QA-27 QA-63 TH-60 |
| C1 Facility profile, licences and certificates | Medium | 19 | AS-1 AS-2 AS-43 CSR-1 CSR-41 CSR-43 FD-1 FD-2 FD-3 FD-4 FD-38 FD-39 FD-42 GM-5 TH-6 TH-15 TH-17 TH-19 TH-65 |
| C2 Occupational safety and health registers | Medium | 48 | AS-62 AS-81 CSR-2 CSR-4 CSR-5 CSR-6 CSR-7 CSR-8 CSR-9 CSR-10 CSR-11 CSR-36 DQ-27 FD-12 FD-13 FD-14 FD-15 FD-16 FD-19 FD-20 FD-21 FD-22 FD-23 FD-25 FD-26 FD-27 FD-28 FD-29 FD-30 FD-31 FD-32 FD-33 FD-34 FD-35 FD-36 GM-28 GM-30 GM-31 GM-44 GM-45 GM-46 GM-69 GM-71 GM-72 GM-73 MT-37 PS-43 TH-55 |
| C3 Labour and worker welfare records | Medium | 38 | AS-22 AS-23 AS-24 AS-50 AS-63 AS-64 CSR-12 CSR-13 CSR-14 CSR-15 CSR-17 CSR-18 CSR-19 CSR-20 CSR-21 CSR-22 CSR-23 CSR-24 CSR-25 CSR-28 CSR-29 CSR-30 CSR-32 CSR-34 FD-7 FD-8 FD-9 FD-10 FD-11 GM-62 GM-63 GM-64 GM-65 GM-66 GM-67 GM-68 GM-70 GM-74 |
| C4 Audit programme, policies and QA management | Medium | 22 | AS-20 AS-40 AS-41 CSR-27 FD-5 FD-6 FD-37 FD-46 QA-5 QA-6 QA-7 QA-29 QA-30 QA-31 QA-32 QA-60 QA-61 QA-71 TH-30 TH-53 TH-62 TH-69 |
| C5 Environment and sustainability | Medium | 16 | AS-25 AS-26 AS-39 AS-47 AS-48 AS-49 AS-55 AS-61 CSR-26 CSR-37 FD-43 TH-48 TH-49 TH-50 TH-51 TH-52 |
| T1 Export and import compliance | Medium | 12 | AS-16 AS-17 AS-69 AS-70 AS-71 AS-75 TH-1 TH-4 TH-5 TH-11 TH-66 TH-68 |
| T2 Trade documents and commercial records | Medium | 5 | AS-78 AS-79 AS-80 FI-31 TH-64 |
| T3 Order suspension, cancellation and cancelled stock | Medium | 2 | CSR-33 TH-59 |
| T4 Subcontracting and make-or-buy | Medium | 6 | AS-72 AS-73 AS-74 TH-2 TH-18 TH-67 |
| L1 Tariff and market intelligence | Low | 22 | AS-3 AS-4 AS-5 AS-6 AS-7 AS-9 AS-10 AS-11 AS-12 AS-13 AS-14 AS-15 AS-51 AS-52 AS-53 AS-54 AS-65 TH-10 TH-13 TH-14 TH-61 TH-72 |
| L2 Incentives and support programmes | Low | 9 | AS-18 AS-38 AS-77 CSR-16 CSR-31 CSR-35 TH-7 TH-8 TH-9 |
| L3 Training and competency library | Low | 25 | AS-59 DQ-85 DQ-86 DQ-87 GA-19 GA-20 GA-21 GA-47 GA-48 GA-49 GA-50 GM-27 GM-38 MT-38 MT-39 MT-40 PS-15 PS-41 PS-42 PS-44 QA-72 QA-73 QA-74 TH-32 TH-54 |
| L4 Supplier collaboration | Low | 3 | AS-35 AS-36 AS-37 |
| L5 Machine-level extras and integrations | Low | 23 | AS-32 AS-34 AS-45 AS-46 AS-57 AS-58 AS-60 AS-67 AS-68 DQ-42 GM-6 GM-7 GM-8 GM-9 GM-10 GM-20 GM-23 GM-24 GM-25 GM-29 GM-34 GM-36 GM-37 |
| L6 Out-of-scope candidates | Low | 3 | AS-21 TH-56 TH-58 |

## 8. Decisions and execution plan (agreed with the owner, 2027-01-01)

Decisions:
1. **Product boundary** — the app also serves the factory floor and its compliance, so M1–M9 and C1–C5 are in scope.
2. **High list** — agreed, all fifteen features.
3. **Trade compliance** — T1 (with T2 and T4) is planned at the next step.
4. **Order cancellation** — a cancellation record with a reason is allowed (T3). This revises the earlier "confirmed orders are final" ruling.
5. **Backend first** — every feature's backend is built and tested before any of its frontend.
6. **Deployment** — decided later; the infrastructure is made ready now.

Execution order. Each wave is: design note → implementation with tests → full gate → merge to `main` → push.

| Wave | Content | Features |
|---|---|---|
| B0 | Land the parked backend: integration cycle 1; backend fixes 8–13; the backend halves of the parked lanes (document codes and variant suggestions, add-on-the-page endpoints, list search and date filters, French and Spanish locale validation) | existing work |
| B1 | Product foundations | K1, P1, P2, P3, P4, P5 |
| B2 | Store and tests | S1, S2, S3, Q1 |
| B3 | Quality core | Q3, Q2, Q4, Q5, Q6, Q7, M1, M2, M3, M4, M9 |
| B4 | Factory floor | M5, M6, M7, M8 |
| B5 | Compliance and the cancellation record | C1–C5, T3 |
| B6 | Trade (design first, as agreed) | T1, T2, T4 |
| F | Frontend for everything above, after the backend waves pass | all |
| I | Infrastructure readiness: CI pipeline, container images, production configuration, deploy and backup runbooks; the hosting decision stays with the owner | — |

"Tested" for a backend wave means: the Unit, Contract, Security and Integration suites are green, the OpenAPI snapshot is regenerated, every new endpoint has a smoke probe, and every new permission has permission-matrix rows.
