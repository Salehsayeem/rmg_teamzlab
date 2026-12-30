param(
    [switch]$ResetDatabase,
    [switch]$NoBrowser
)

$ErrorActionPreference = 'Stop'

$repoRoot     = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$webRoot      = Join-Path $repoRoot 'apps\web'
$webStartPort = 3000
$apiStartPort = 5000

# Owner rule (2026-12-15): a busy port floats to the next free one. Two probes, because
# either can see a holder the other misses: the listener table (any interface, including a
# wildcard bind) and a real loopback bind (a port held in a non-listening state).
function Test-PortBusy {
    param(
        [int]$Port
    )

    if (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue) {
        return $true
    }

    $probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $Port)
    try {
        $probe.Start()
        return $false
    }
    catch [System.Net.Sockets.SocketException] {
        return $true
    }
    finally {
        # Runs before either return reaches the caller, so the port is free again for the server.
        $probe.Stop()
    }
}

function Get-AvailablePort {
    param(
        [int]$StartPort
    )

    $port = $StartPort
    while (Test-PortBusy -Port $port) {
        $port++
    }
    return $port
}

function Wait-Url {
    param(
        [string]$Url,
        [int]$TimeoutSeconds = 180
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 5
            if ($response.StatusCode -ge 200 -and $response.StatusCode -lt 500) {
                return $true
            }
        }
        catch {
            # Not up yet.
        }
        Start-Sleep -Seconds 2
    }
    return $false
}

if (-not (Test-Path (Join-Path $repoRoot '.env'))) {
    throw 'Missing repository .env. Copy .env.example to .env and configure PostgreSQL and Jwt__Key first.'
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK is required. Install .NET SDK 11.0.100 and try again.'
}

$dotnetVersion = (& dotnet --version).Trim()

if ($LASTEXITCODE -ne 0 -or $dotnetVersion -notmatch '^11\.') {
    throw 'The .NET SDK is required. Install .NET SDK 11.0.100 and try again.'
}

Write-Host "Using .NET SDK $dotnetVersion."

if (-not (Get-Command npm -ErrorAction SilentlyContinue)) {
    throw 'npm was not found. Install Node.js 20.9 or newer and try again.'
}

# Stop stale processes of THIS checkout only: its API/worker binaries by path and its Next.js
# dev server by the node_modules path on the command line. Another project's servers on the
# same default ports are left alone and make the port float below.
$repoPrefix = $repoRoot + [System.IO.Path]::DirectorySeparatorChar
Get-Process -Name 'Api', 'Workers' -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($repoPrefix, [System.StringComparison]::OrdinalIgnoreCase) } |
    Stop-Process -Force

Get-CimInstance Win32_Process -Filter "Name = 'node.exe'" |
    Where-Object { $_.CommandLine -and $_.CommandLine.IndexOf($webRoot, [System.StringComparison]::OrdinalIgnoreCase) -ge 0 } |
    ForEach-Object {
        Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
    }

if ($ResetDatabase) {
    $confirmation = Read-Host 'This will DROP all project tables and their data. Type RESET to continue'

    if ($confirmation -cne 'RESET') {
        throw 'Database reset cancelled.'
    }

    Push-Location $repoRoot

    try {
        & dotnet run --project src/Database -- reset

        if ($LASTEXITCODE -ne 0) {
            throw 'Database reset failed. Check PostgreSQL and the connection string in .env.'
        }
    }
    finally {
        Pop-Location
    }
}

if (-not (Test-Path (Join-Path $webRoot 'node_modules'))) {
    Push-Location $webRoot

    try {
        & npm ci

        if ($LASTEXITCODE -ne 0) {
            throw 'Frontend dependency installation failed.'
        }
    }
    finally {
        Pop-Location
    }
}

Push-Location $repoRoot

try {
    & dotnet build RMG.slnx

    if ($LASTEXITCODE -ne 0) {
        throw 'The .NET solution build failed.'
    }
}
finally {
    Pop-Location
}

# Picked after the build so the window between the probe and the servers binding stays short.
$webPort = Get-AvailablePort -StartPort $webStartPort
$apiPort = Get-AvailablePort -StartPort $apiStartPort

if ($apiPort -eq $webPort) {
    $apiPort = Get-AvailablePort -StartPort ($apiPort + 1)
}

# Each window sets its own environment. The API runs in Development (demo seed on boot,
# OpenAPI) and learns the web port so dev-mode invite/verify links open the right one; the
# web learns the API port, because NEXT_PUBLIC_API_URL is the only place it resolves the API
# base (apps/web/src/lib/api.ts) and its default is the unfloated 5000.
$apiCommand    = '$env:ASPNETCORE_ENVIRONMENT = ''Development''; $env:Invite__AcceptBaseUrl = ''http://localhost:{0}''; dotnet run --no-build --project src/Api --no-launch-profile --urls http://localhost:{1}' -f $webPort, $apiPort
$workerCommand = 'dotnet run --no-build --project src/Workers'
$webCommand    = '$env:NEXT_PUBLIC_API_URL = ''http://localhost:{0}/api/v1''; npm run dev -- --port {1}' -f $apiPort, $webPort

Start-Process -FilePath 'powershell.exe' `
    -WorkingDirectory $repoRoot `
    -ArgumentList @(
        '-NoExit',
        '-NoProfile',
        '-ExecutionPolicy',
        'Bypass',
        '-Command',
        $apiCommand
    )

Start-Process -FilePath 'powershell.exe' `
    -WorkingDirectory $repoRoot `
    -ArgumentList @(
        '-NoExit',
        '-NoProfile',
        '-ExecutionPolicy',
        'Bypass',
        '-Command',
        $workerCommand
    )

Start-Process -FilePath 'powershell.exe' `
    -WorkingDirectory $webRoot `
    -ArgumentList @(
        '-NoExit',
        '-NoProfile',
        '-ExecutionPolicy',
        'Bypass',
        '-Command',
        $webCommand
    )

$webUrl = "http://localhost:$webPort"
$apiUrl = "http://localhost:$apiPort"

Write-Host ''
Write-Host 'Started (each service keeps its own window; close those windows to stop):'
Write-Host "  Frontend   $webUrl"
Write-Host "  API        $apiUrl  (Development)"
Write-Host '  Worker     outbox dispatcher'
Write-Host "  Wiring     frontend -> $apiUrl/api/v1; invite/verify links -> $webUrl"

if ($webPort -ne $webStartPort -or $apiPort -ne $apiStartPort) {
    Write-Host '  Note: a default port was busy, so that service moved to the next free port.' -ForegroundColor Yellow
}

Write-Host 'First page load compiles on demand. Allow ~15-30 seconds before judging it stuck.'

if (-not $NoBrowser) {
    if (-not (Wait-Url -Url $apiUrl -TimeoutSeconds 120)) {
        Write-Host 'The API did not answer within 120 seconds. Check its window.' -ForegroundColor Yellow
    }

    if (Wait-Url -Url "$webUrl/en/login" -TimeoutSeconds 180) {
        Start-Process $webUrl
    }
    else {
        Write-Host "The frontend did not answer within 180 seconds. Open $webUrl once its window reports Ready." -ForegroundColor Yellow
    }
}
