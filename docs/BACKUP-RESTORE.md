# Backup & Restore Runbook (PostgreSQL) — Wave 3 item 7

Pilot-grade, single-node PostgreSQL. Credentials live in the repo-root `.env`
(`ConnectionStrings__Default`, `Host/Port/Database/Username/Password`). The psql
binaries live under `C:\Program Files\PostgreSQL\<v>\bin` (match `pg_dump`/`psql`
versions to the server's major version).

## Backup

```bash
# Logical backup of the dev database (adjust database/host/password from .env):
PGPASSWORD=<password> "/c/Program Files/PostgreSQL/<v>/bin/pg_dump" \
  -h localhost -p 5432 -U postgres \
  -Fc -f rmg_teamzlab-$(date +%Y%m%d-%H%M).dump rmg_teamzlab
```

- `-Fc` (custom format) is compressed and allows selective restore + `pg_restore --jobs`.
- Keep at least the last 7 daily dumps; the file is small at pilot scale (< a few MB).
- Never back up the E2E/smoke scratch DBs (`rmg_t23_scratch`, `rmg_repro_*`) — they are
  disposable and rebuilt by the harnesses every run.

## Restore

```bash
# 1. Drop and recreate the target database (WITH (FORCE) clears connected sessions):
PGPASSWORD=<password> psql -h localhost -U postgres -d postgres \
  -c 'DROP DATABASE IF EXISTS rmg_teamzlab WITH (FORCE); CREATE DATABASE rmg_teamzlab;'

# 2. Restore the dump:
PGPASSWORD=<password> pg_restore -h localhost -U postgres -d rmg_teamzlab \
  --no-owner --jobs 4 rmg_teamzlab-YYYYMMDD-HHMM.dump
```

## Verify after restore

1. `dotnet ef database update --project src/Database --context RmgDbContext` is a no-op
   (migrations already applied in the dump — if it wants to apply anything, the dump predates
   the current schema: stop and re-check instead of migrating over a partial restore).
2. Start the API (`start-dev.bat`) and sign in with a seeded account — the login path exercises
   tenant, user, role, permission tables.
3. `bash scripts/smoke.sh` — every probe green (`N passed, 0 failed` in its summary)
   against the restored database is the pass bar.

## Notes

- The schema is single-`public` (no per-module schemas); a restored database listing `iam`/`org`
  schemas is an old-layout backup — run `DbReset.ResetAsync` (or the API's `db reset`) once after
  restore only if you accept losing data: reset drops tables, not a healing tool for backups.
- `pg_dump` on the same major version as the server avoids restore surprises; restoring an older
  dump onto a newer server is fine, the reverse often is not.
