# Windows development stack. Run without arguments to start, or use Stop Social
# and Start Social around a change. Versions returns the managed build identities.
# Only stop processes started by this checkout.
param(
    [ValidateSet("Start", "Stop", "Status", "Versions")]
    [string]$Action = "Start",
    [ValidateSet("All", "Social", "GameService", "GameService-2")]
    [string]$Target = "All",
    # Two starts a second GameService on the same database, which the workers and SocialService
    # know, so either of them can stop while the World plays on. The client knows the first only.
    [ValidateRange(1, 2)]
    [int]$GameServices = 1
)

$ErrorActionPreference = "Stop"
$StackStepPrefix = "local"
. (Join-Path $PSScriptRoot "LocalStackCommon.ps1")
. (Join-Path $PSScriptRoot "DeployStackCommon.ps1")
. (Join-Path $PSScriptRoot "ci/ReleaseVersions.ps1")
$root = Split-Path $PSScriptRoot -Parent
$run = Join-Path $root "artifacts/local-stack"
$gameUrl = "http://localhost:5000"
$secondGameUrl = "http://localhost:5001"
$socialUrl = "http://localhost:5010"
$services = @(
    @{ Name = "GameService"; Project = "GameService"; Port = 5000; Url = $gameUrl }
    @{ Name = "GameService-2"; Project = "GameService"; Port = 5001; Url = $secondGameUrl }
    @{ Name = "SimulationWorker"; Project = "SimulationWorker"; Port = 27015; Shard = "local-shard-1" }
    @{ Name = "StressArena"; Project = "SimulationWorker"; Port = 27016; Shard = "local-shard-2" }
    @{ Name = "SocialService"; Project = "SocialService"; Port = 5010; Url = $socialUrl }
)
# The second GameService belongs to the stack when it is asked for, and from then until it is stopped.
if ($GameServices -lt 2 -and $Target -ne "GameService-2" -and
    -not (Test-Path -LiteralPath (Join-Path $run "GameService-2.json"))) {
    $services = @($services | Where-Object { $_.Name -ne "GameService-2" })
}
$gameUrls = @($services | Where-Object { $_.Project -eq "GameService" } | ForEach-Object { $_.Url })
if ($Target -eq "Social") {
    $services = @($services | Where-Object { $_.Project -eq "SocialService" })
}
elseif ($Target -ne "All") {
    $services = @($services | Where-Object { $_.Name -eq $Target })
}

function Initialize-LocalEnvironment {
    $path = Join-Path $root ".env"
    if (Test-Path -LiteralPath $path) { return }

    $template = [IO.File]::ReadAllText((Join-Path $root ".env.example"))
    foreach ($placeholder in [regex]::Matches($template, 'replace-with-[a-z0-9-]+').Value | Select-Object -Unique) {
        $template = $template.Replace($placeholder, (New-DeployRandomSecret))
    }
    $stream = [IO.File]::Open($path, "CreateNew", "Write", "None")
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes($template)
        $stream.Write($bytes, 0, $bytes.Length)
    }
    finally { $stream.Dispose() }
    Write-Step "Created .env with random local credentials."
}

function Get-LocalProcess($Service) {
    if (-not (Test-Path -LiteralPath $Service.Record)) { return }
    $record = Get-Content -Raw -LiteralPath $Service.Record | ConvertFrom-Json
    $process = Get-Process -Id $record.Id -ErrorAction SilentlyContinue
    if ($process -and $process.Path -eq $Service.Exe -and $process.StartTime.ToFileTimeUtc() -eq $record.Start) {
        return $process
    }
}

function Get-LocalListener($Service) {
    if ($Service.Shard) { Get-UdpListener $Service.Port }
    else { Get-TcpListener $Service.Port }
}

function Test-LocalReady($Service) {
    if ($Service.Shard) {
        # Any GameService that answers knows the Shard.
        return [bool]($gameUrls | Where-Object { Test-ShardOnline $_ $Service.Shard } | Select-Object -First 1)
    }
    Test-HttpReady "$($Service.Url)/health/ready"
}

function Start-LocalService($Service) {
    $name = $Service.Name
    $process = Get-LocalProcess $Service
    if (-not $process) {
        $listener = Get-LocalListener $Service
        if ($listener) {
            throw "$name port $($Service.Port) belongs to unmanaged process $($listener.OwningProcess). It was left running."
        }

        Write-Step "Building $name."
        $buildLog = Join-Path $run "$name.build.log"
        $project = "src/Server/$($Service.Project)"
        $revision = Get-CleanReleaseCommit $root
        if ((Invoke-Logged "dotnet" @("build", $project, "-o", $Service.Output, "-v", "q") $buildLog) -ne 0) {
            throw "Building $name failed. See $buildLog."
        }
        if ($revision -cne (Get-CleanReleaseCommit $root)) { $revision = 'unknown' }

        $environment = @{ DOTNET_ENVIRONMENT = "Development"; ASPNETCORE_ENVIRONMENT = "Development" }
        if ($Service.Url) { $environment.ASPNETCORE_URLS = $Service.Url }
        if ($gameUrls.Count -gt 1) {
            $environment.SimulationWorker__GameServiceBaseUrl = $gameUrls -join ";"
            $environment.Social__GameServiceBaseUrl = $gameUrls -join ";"
            # The development bots live in the memory of one process, so GameService refuses them.
            $environment.DevelopmentSimulationBots__Enabled = "false"
            # As in a deployment, a stopping process still answers until the callers have noticed.
            $environment.Http__ShutdownDrainSeconds = "5"
        }
        if ($name -eq "StressArena") {
            $profiles = Get-Content "$project/Properties/launchSettings.json" -Raw | ConvertFrom-Json
            foreach ($setting in $profiles.profiles.StressArena.environmentVariables.PSObject.Properties) {
                $environment[$setting.Name] = $setting.Value
            }
        }

        $process = Start-StackProcess $name $Service.Exe @() $environment $run $root
        try {
            @{ Id = $process.Id; Start = $process.StartTime.ToFileTimeUtc(); Revision = $revision; GameServices = $gameUrls.Count } |
                ConvertTo-Json | Set-Content -LiteralPath $Service.Record
            Wait-Until {
                (Get-LocalListener $Service).OwningProcess -eq $process.Id -and (Test-LocalReady $Service)
            } "$name readiness" $process $null 150 $run
            if ($name -eq "SocialService") {
                Wait-Until { Test-HttpReady "$socialUrl/health/game" } "SocialService authentication with GameService" $process $null 10 $run
            }
        }
        catch {
            Stop-StackProcess $process $name
            if ($process.HasExited -and (Test-Path -LiteralPath $Service.Record)) {
                Remove-Item -LiteralPath $Service.Record
            }
            throw
        }
    }
    elseif ((Get-LocalListener $Service).OwningProcess -ne $process.Id -or -not (Test-LocalReady $Service)) {
        throw "$name is running but not ready. See $run."
    }
    elseif ($name -ne "GameService-2" -and $gameUrls.Count -gt 1 -and
        (Get-Content -Raw -LiteralPath $Service.Record | ConvertFrom-Json).GameServices -ne $gameUrls.Count) {
        throw "$name was started for one GameService. Stop the stack, then start it with -GameServices 2."
    }
    elseif ($name -eq "SocialService" -and -not (Test-HttpReady "$socialUrl/health/game")) {
        throw "The running SocialService cannot authenticate with GameService. Check the shared key and $run."
    }
    Write-Step "$name ready on $($Service.Port) (PID $($process.Id))."
}

$lock = $null
Push-Location $root
try {
    $null = New-Item -ItemType Directory -Force -Path $run
    $lock = [IO.File]::Open((Join-Path $run "stack.lock"), "OpenOrCreate", "Write", "None")
    if ($Action -ne 'Versions') { Write-Step "Logs: $run" }
    if ($Action -eq "Start") {
        Initialize-LocalEnvironment
        if ($Target -eq "All") {
            Write-Step "Waiting for PostgreSQL and Redis."
            $composeLog = Join-Path $run "compose.log"
            if ((Invoke-Logged "docker" @("compose", "up", "-d", "--no-recreate", "--wait") $composeLog) -ne 0) {
                throw "Check Docker Desktop and .env. See $composeLog."
            }
        }
        & (Join-Path $PSScriptRoot "Initialize-SocialService.ps1")
    }
    if ($Action -eq "Stop") { [array]::Reverse($services) }
    foreach ($service in $services) {
        $name = $service.Name
        $service.Output = Join-Path $run $name
        $service.Exe = Join-Path $service.Output "Mmorpg.$($service.Project).exe"
        $service.Record = Join-Path $run "$name.json"
        if ($Action -eq "Start") {
            Start-LocalService $service
            continue
        }

        $process = Get-LocalProcess $service
        if ($Action -eq "Stop") {
            if ($process) {
                Stop-StackProcess $process $name
                if (-not $process.HasExited) { throw "$name did not stop." }
            }
            else { Write-Step "No managed $name to stop." }
            if (Test-Path -LiteralPath $service.Record) { Remove-Item -LiteralPath $service.Record }
            continue
        }

        $listener = Get-LocalListener $service
        if ($Action -eq 'Versions') {
            $version = 'offline'
            if ($listener) {
                $version = 'unmanaged'
                if ($process -and $listener.OwningProcess -eq $process.Id) {
                    $record = Get-Content -Raw -LiteralPath $service.Record | ConvertFrom-Json
                    $version = Get-LocalReleaseVersion $service $process $record
                }
            }
            [pscustomobject]@{ Name = $name; Component = $service.Project; Version = $version }
            continue
        }
        if (-not $listener) { Write-Step "$name offline." }
        elseif ($listener.OwningProcess -ne $process.Id) { Write-Step "$name port in use by unmanaged PID $($listener.OwningProcess)." }
        elseif (-not (Test-LocalReady $service)) { Write-Step "$name not ready." }
        elseif ($name -eq "SocialService" -and -not (Test-HttpReady "$socialUrl/health/game")) {
            Write-Step "SocialService cannot authenticate with GameService."
        }
        else {
            $record = Get-Content -Raw -LiteralPath $service.Record | ConvertFrom-Json
            $version = Get-LocalReleaseVersion $service $process $record
            Write-Step "$name ready on $($service.Port) (PID $($process.Id)). Version $version"
        }
    }
}
finally {
    if ($lock) { $lock.Dispose() }
    Pop-Location
}
