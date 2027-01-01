
# Git discipline (owner standing order, 2026-11-29)
Commit and push finished work WITHOUT being asked: after every verified, gate-green wave/task/fix, commit with a proper message + Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com> trailer and push to origin main. Never push unverified code — run the gates/suites first; if the tree carries another session's in-progress work, verify it (build + suites) before committing and pushing it.

# Token discipline (owner standing order, 2027-01-01)

Every token is paid for by the owner: work that needs a small effort must not cost a large one. Quality is unchanged — the gates, the review lenses and "never push unverified code" all stand; only the spending changes. When doing a step more cheaply would risk quality, spend the tokens and say why.

- **Think at the level the task needs.** Lookups, status checks, mechanical edits and merges: act, do not deliberate. Deep reasoning is for design decisions, security, money and data correctness, migrations, and hard bugs.
- **Read little, and once.** Locate with grep, then read only that line range. Never re-read a file just edited. Keep tool output small — `| tail`, `| head`, `wc -l`, counts — a whole build or test log in context costs more than the work it describes.
- **One script beats many manual edits** when the same change lands on several files.
- **Subagents only for parallel, isolated work** the main session cannot do in a few small calls. One bounded task per agent, a short brief (goal, files, constraints, done-check), no exploring outside it. An agent re-sends its whole context on every step (a 150k-token agent costs 150k per call), so agents stay short-lived: have them write results to files, and continue long work with a FRESH agent pointed at those files, never the old one. Do not fan out more agents than free memory and the account's usage limit allow.
- **Tests: filtered while iterating, full once.** During a slice run only that slice's tests (name or project filter); the full regression gate runs once per wave, before merge, as before.
- **No polling.** Wait for notifications instead of re-checking; do not post status notes that say nothing new.
- **Codebase questions:** for "where is X / what connects to X" use the `graphify` skill (the graph lives in `graphify-out/`) before reading files.
- **Say less.** Owner updates are short lists: the recommendation, not every option considered.

# Domain knowledge (owner reference library, 2027-01-01)
The owner's RMG reference documents are captured in `docs/knowledge/rmg-knowledge-base.md`: competency standards, ILO factory-design guidance, BGMEA's Apparel Story, a thesis, a CSR paper and a Bangla machine-operation handbook. Read that file for garment-domain facts, checklists and Bangla terms instead of asking for the PDFs again, and cite idea IDs from its Part B. The prioritised list of features it adds is `docs/superpowers/plans/2027-01-01-rmg-knowledge-adoption.md`.

# Ponytail (owner standing order, 2027-01-02)
Before writing or changing code, load the `ponytail` skill and follow it: the smallest change that fully solves the task, reusing what the codebase already has; no abstraction, option or "for later" code nobody asked for — and never less than the task needs (callers, tests, validation, security). Apply SOLID where it removes code (one mechanism with a validator per kind instead of a copy per feature), not where it adds layers.
