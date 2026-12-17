# Run the loopback WebSocket workload against a leased PostgreSQL test database.
param(
    [ValidateRange(20, 5000)][int]$Players = 1000,
    [ValidateRange(2, 200)][int]$GroupSize = 100
)

$ErrorActionPreference = "Stop"
if ($GroupSize % 2 -or $Players % $GroupSize) {
    throw "Choose an even GroupSize that divides Players into whole friend groups."
}

$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$folder = Join-Path $root ("artifacts/social/" + (Get-Date -Format "yyyyMMdd-HHmmss-fff"))
$project = Join-Path $root "tests/Server/Mmorpg.SocialService.Tests"
$envFile = Join-Path $root ".env"
$compose = @("compose", "--env-file", $envFile, "-f", (Join-Path $root "docker-compose.test.yml"))
$started = $false
$previous = @{}
foreach ($name in "MMORPG_TEST_POSTGRES", "MMORPG_SOCIAL_PLAYERS", "MMORPG_SOCIAL_GROUP", "MMORPG_SOCIAL_RESULT") {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name)
}

try {
    if (-not $env:MMORPG_TEST_POSTGRES) {
        foreach ($line in Get-Content -LiteralPath $envFile) {
            if ($line -match '^\s*MMORPG_TEST_POSTGRES\s*=(.+)$') {
                $env:MMORPG_TEST_POSTGRES = $Matches[1].Trim()
                break
            }
        }
        if (-not $env:MMORPG_TEST_POSTGRES) { throw "Configure MMORPG_TEST_POSTGRES as tests/README.md describes." }

        $existing = @(docker @compose ps --status running --services)
        if ($LASTEXITCODE) { throw "Could not check the test containers." }
        if ($existing -notcontains "postgres") {
            # Only tear down our own project, even if another test starts while we run.
            $compose += @("-p", "shooter-social-$([guid]::NewGuid().ToString('N'))")
            $started = $true
            docker @compose up -d --wait postgres
            if ($LASTEXITCODE) { throw "Could not start the test database." }
        }
    }

    $env:MMORPG_SOCIAL_PLAYERS = "$Players"
    $env:MMORPG_SOCIAL_GROUP = "$GroupSize"
    $env:MMORPG_SOCIAL_RESULT = Join-Path $folder "result.json"
    $null = New-Item -ItemType Directory -Path $folder
    dotnet test $project -c Release --verbosity quiet --filter "FullyQualifiedName~MeasureSocialSockets"
    if ($LASTEXITCODE -or -not (Test-Path -LiteralPath $env:MMORPG_SOCIAL_RESULT)) {
        throw "The WebSocket benchmark did not complete."
    }

    $result = Get-Content -LiteralPath $env:MMORPG_SOCIAL_RESULT -Raw | ConvertFrom-Json
    Write-Host "$Players players, $($result.friends) friends per player. $env:MMORPG_SOCIAL_RESULT"
    $result.phases | Format-Table name, samples,
        @{ Label = "Seconds"; Expression = { [math]::Round($_.seconds, 3) } },
        @{ Label = "Samples/s"; Expression = { [math]::Round($_.perSecond) } },
        @{ Label = "p50 ms"; Expression = { [math]::Round($_.p50Ms, 1) } },
        @{ Label = "p95 ms"; Expression = { [math]::Round($_.p95Ms, 1) } },
        @{ Label = "p99 ms"; Expression = { [math]::Round($_.p99Ms, 1) } },
        @{ Label = "Bytes/sample"; Expression = { $_.allocatedBytesPerSample } } -AutoSize |
        Out-String -Width 160 | Write-Host
}
finally {
    foreach ($name in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previous[$name])
    }
    if ($started) {
        docker @compose down
        if ($LASTEXITCODE) { throw "Could not stop the test database." }
    }
}
