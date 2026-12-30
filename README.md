# RMG TeamzLab

RMG is a local development project with a Next.js frontend, an ASP.NET Core API,
a background outbox worker, and PostgreSQL.

## Requirements

- Windows
- .NET SDK `11.0.100` (selected by [`global.json`](./global.json))
- Node.js 20.9 or newer and npm
- PostgreSQL

## First-time setup

1. Start PostgreSQL and create the local database configured in your connection
   string. The example uses `localhost:5433` and database `rmg_teamzlab`; change
   these values to match your PostgreSQL installation.
2. Copy `.env.example` to `.env` in the repository root. Update
   `ConnectionStrings__Default` with your local PostgreSQL username/password
   and set `Jwt__Key` to a secret of at least 32 characters. Keep `.env` local;
   it is git-ignored.
3. Initialize the local development schema and demo data:

   ```powershell
   dotnet run --project src/Database -- reset
   ```

   **Warning:** `reset` drops the project's `org`, `iam`, `pdm`, `ord`,
   `outbox`, and `audit` schemas, then recreates and seeds them. Run it only
   against your local development database; it deletes data in those schemas.
4. Start the project using the one-click launcher below.

## One-click startup

Double-click [`start-dev.bat`](./start-dev.bat), or run this from PowerShell in
the repository root:

```powershell
.\scripts\start-dev.ps1
```

The launcher checks the local configuration, installs frontend packages if
needed, builds the .NET solution, and opens separate terminal windows for the
API, worker, and frontend. It waits for both to answer, then opens the frontend
in your browser.

| Service | URL |
| --- | --- |
| Frontend | <http://localhost:3000> |
| API | <http://localhost:5000> |
| API OpenAPI document (Development only) | <http://localhost:5000/openapi/v1.json> |

These are the default ports. When one is busy, that service moves to the next
free port: the launcher wires the frontend to the API's actual port, points
dev invite/verify links at the frontend's actual port, and prints the addresses
to use. Before starting, it stops any API, worker, and frontend processes left
over from this checkout; other projects' servers are left alone.

Run `.\start-dev.bat -NoBrowser` to start everything without opening a browser.

Automated and agent verification runs the stack on API **5101** / web **3101** (per `docs/01_Plan.md`), while the interactive owner ports above remain 3000/5000.

The API runs in Development mode and seeds the demo account on startup. Default
local login:

- Email: `admin@tzl.demo`
- Password: the `Seed__AdminPassword` value in `.env` (defaults to `Admin#12345`)

The seeded demo logins `admin@tzl.demo`, `merchandiser@tzl.demo`, and
`approver@tzl.demo` all share that same password (`Seeder.DefaultAdminPassword`,
overridable via `Seed__AdminPassword` env var / `Seed:AdminPassword` config).
**Before any shared deploy:** rotate the seed password away from the public
default, and note the login page's demo quick-sign-in buttons hardcode
`Admin#12345` (`apps/web/src/components/auth/LoginForm.tsx`) — that constant
must be kept in sync with the override. Quick sign-in is a demo-only
affordance; this whole seed setup assumes a localhost-only deployment.

Keep the API, worker, and frontend terminal windows open while using the app.
Close those windows to stop the services. PostgreSQL must remain running.

To recreate the demo database later, run the reset command in First-time setup
again, or run `.\scripts\start-dev.ps1 -ResetDatabase`. The launcher asks you
to type `RESET` before continuing. Both options delete the existing project
schemas and their data.

## Useful commands

Run the frontend alone from `apps/web`:

```powershell
npm run dev
```

Run the API alone from the repository root:

```powershell
dotnet run --project src/Api --no-launch-profile --urls http://localhost:5000
```

Run the outbox worker alone:

```powershell
dotnet run --project src/Workers
```
