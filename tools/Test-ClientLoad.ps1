# Measures one real client among the bots of a scenario in tools/load for the benchmark engine, which
# built the services, the bots and the player before. docs/BENCHMARK.md describes the client tasks.
#
# It starts the same disposable stack as tools/Test-Load.ps1, joins the bots, and then runs the release
# player of tools/Build-Client.ps1 -CrowdBenchmark at 1920x1080 until it recorded its frames. The run
# folder artifacts/load/benchmark-<id> keeps every log, crowd-run.json with the frames, and
# background.json with what other programs used meanwhile. It always stops what it started.
#
# Exit codes: 0 the client finished its checks, 1 the game did not let it, as crowd.failed says, 2 it never
# got that far. The file crash names a service or a client that crashed or hung during the run.
param(
    # The file name in tools/load without .json.
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^client-[a-z0-9-]+$')]
    [string]$Scenario,
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-f]{32}$')]
    [string]$BenchmarkId,
    [Parameter(Mandatory = $true)]
    [ValidateRange(1, 1000)]
    [int]$Bots,
    # How many Mobs of the scenario's World variant the client must show before it records.
    [int]$Mobs = 0,
    # How long the client stands and records before the rest of a route.
    [Parameter(Mandatory = $true)]
    [ValidateRange(1, 3600)]
    [int]$DurationSeconds,
    [Parameter(Mandatory = $true)]
    [int]$Seed,
    # The benchmark engine. The run stops and cleans up when that process ends.
    [int]$OwnerProcessId = 0,
    [int]$ReadyTimeoutSeconds = 180
)

$ErrorActionPreference = "Stop"
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$StackStepPrefix = "client"
. (Join-Path $PSScriptRoot "LocalStackCommon.ps1")
. (Join-Path $PSScriptRoot "LoadLifecycle.ps1")
. (Join-Path $PSScriptRoot "LoadStack.ps1")
. (Join-Path $PSScriptRoot "ClientCrowdCommon.ps1")
. (Join-Path $PSScriptRoot "LoadMonitor.ps1")
$owner = Open-LoadOwner $OwnerProcessId
$composeFile = Join-Path $repositoryRoot "docker-compose.stack-stress.yml"
$scenarioPath = Join-Path $repositoryRoot "tools\load\$Scenario.json"
$runFolder = Join-Path $repositoryRoot "artifacts\load\benchmark-$BenchmarkId"
if ($env:COMPOSE_PROJECT_NAME -cne "benchmark-$BenchmarkId" -or (Test-Path -LiteralPath $runFolder)) {
    throw "Expected a new benchmark run and a matching isolated Compose project."
}

$projectPath = Join-Path $repositoryRoot "src\Client"
$playerExe = Join-Path $projectPath "Builds\local-release-crowd\MMORPG.exe"
$gameServiceExe = Join-Path $repositoryRoot "src\Server\GameService\bin\Release\net10.0\Mmorpg.GameService.exe"
$workerExe = Join-Path $repositoryRoot "src\Server\SimulationWorker\bin\Release\net10.0\Mmorpg.SimulationWorker.exe"
$botsExe = Join-Path $repositoryRoot "tools\ActiveSimulationBots\bin\Release\net10.0\Mmorpg.Tools.ActiveSimulationBots.exe"
$generatorExe = Join-Path $repositoryRoot "tools\StackStressGenerator\bin\Release\net10.0\Mmorpg.Tools.StackStressGenerator.exe"
$playerLog = Join-Path $runFolder "player.log"
# The player writes crowd-run.json and asks with crowd-run-sword.request.
$label = "run"
$resultPath = Join-Path $runFolder "crowd-$label.json"
# A healthy client takes a third of this. The checks of the player end a slow one earlier.
$playerSeconds = $DurationSeconds + 600
# The longest time without a sample of what other programs use, as in Measure-ClientCrowd.ps1.
$sampleGapSeconds = 10.0

function Start-Player([hashtable]$Environment) {
    $info = [Diagnostics.ProcessStartInfo]::new($playerExe,
        "-screen-fullscreen 0 -screen-width 1920 -screen-height 1080 -logFile ""$playerLog""")
    $info.WorkingDirectory = Split-Path -Parent $playerExe
    $info.UseShellExecute = $false
    foreach ($key in $Environment.Keys) { $info.EnvironmentVariables[$key] = $Environment[$key] }
    [Diagnostics.Process]::Start($info)
}

# What other programs used, or nothing when the samples do not cover the time.
function Save-BackgroundLoad([DateTime]$From, [DateTime]$To) {
    # The sample that covers the last seconds comes after them.
    Start-Sleep -Seconds 4
    $load = Measure-Load $loadPath $From $To $sampleGapSeconds
    if (Test-LoadCovered $load $sampleGapSeconds) {
        [ordered]@{
            processors = [Math]::Round($load.ForeignProcessors, 2)
            graphicsPercent = [Math]::Round($load.ForeignGpuPercent, 1)
            playerMiB = $load.PlayerPrivateMegabytes
            top = $load.ForeignNames -join ", "
        } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $runFolder "background.json") -Encoding utf8
    }
}

# The check that failed first. Unity logs the type and message of an exception on a line of its own.
function Get-PlayerFailure {
    $line = (Read-SharedText $playerLog) -split "`r?`n" | Where-Object { $_ -match '^\w*Exception: \S' } | Select-Object -First 1
    if (-not $line) { return "" }
    ". " + $line.Substring(0, [Math]::Min(200, $line.Length)).TrimEnd('.', ' ')
}

$exitCode = 2
$containersStarted = $false
$gameService = $null
$worker = $null
$botProcess = $null
$player = $null
$monitor = $null
# A secret for this run only, never printed.
$botSecret = [Guid]::NewGuid().ToString("N") + [Guid]::NewGuid().ToString("N")
Push-Location $repositoryRoot
try {
    New-Item -ItemType Directory -Force -Path $runFolder | Out-Null
    if (-not (Test-Path -LiteralPath $playerExe -PathType Leaf)) {
        throw "The client player is missing. Build it with tools/Build-Client.ps1 -Environment local -CrowdBenchmark."
    }

    $planResult = Invoke-Captured $generatorExe @("plan", "--scenario", $scenarioPath, "--run-folder", $runFolder,
        "--bots", "$Bots", "--duration-seconds", "$DurationSeconds", "--seed", "$Seed")
    if ($planResult.ExitCode -ne 0) {
        throw "The scenario is invalid: $($planResult.Error.Trim())"
    }

    $loadPlan = $planResult.Output | ConvertFrom-Json
    # The town route is the only client scenario on this shard.
    $route = $loadPlan.shardId -eq "local-shard-1"
    Assert-PortsFree (@($loadPlan.tcpPorts) + @($loadPlan.containerTcpPorts)) @($loadPlan.udpPorts)
    if ($loadPlan.worldVariantPath) {
        $variant = Invoke-Captured $generatorExe @("world-variant", "--scenario", $scenarioPath, "--run-folder", $runFolder)
        if ($variant.ExitCode -ne 0) {
            throw "The World variant could not be written: $($variant.Error.Trim())"
        }
        if ($variant.Output -notmatch "keeps the checked-in collision revision") {
            throw "The World variant changes the collision revision, so the client would refuse to join it."
        }
    }

    Assert-LoadRequested $runFolder $owner
    Write-Step "Starting the disposable stack."
    $containersStarted = $true
    if ((Invoke-Logged "docker" @("compose", "-f", $composeFile, "up", "-d", "--wait", "--wait-timeout", "120") (Join-Path $runFolder "docker-compose-up.log")) -ne 0) {
        throw "docker compose up failed. See docker-compose-up.log."
    }

    Assert-LoadRequested $runFolder $owner
    $gameEnvironment = ConvertTo-Hashtable $loadPlan.gameServiceEnvironment
    $gameEnvironment["DevelopmentSimulationBots__Enabled"] = "true"
    $gameEnvironment["ACTIVE_SIMULATION_BOTS_SECRET"] = $botSecret
    $gameService = Start-StackProcess "game-service" $gameServiceExe @() $gameEnvironment $runFolder $repositoryRoot
    Wait-Until { Test-HttpReady "$($loadPlan.gameServiceUrl)/health/ready" } "GameService readiness" $gameService (Join-Path $runFolder "game-service.log") $ReadyTimeoutSeconds $runFolder

    $workerEnvironment = ConvertTo-Hashtable $loadPlan.workerEnvironment
    # 1,000 bots, the client, and eight slots that stay reserved.
    $workerEnvironment["SimulationWorker__MaxConnections"] = "1009"
    $workerLog = Join-Path $runFolder "simulation-worker.log"
    $worker = Start-StackProcess "simulation-worker" $workerExe @() $workerEnvironment $runFolder $repositoryRoot
    Wait-Until { Test-ShardOnline $loadPlan.gameServiceUrl $loadPlan.shardId } "The registration of $($loadPlan.shardId)" $worker $workerLog $ReadyTimeoutSeconds $runFolder

    Assert-LoadRequested $runFolder $owner
    $botSettings = Get-CrowdBotSettings $(if ($route) { "Route" } else { "Standing" }) $Bots
    $botSettings.Seed = $Seed
    $botsLog = Join-Path $runFolder "bots.log"
    $botArguments = @("--ActiveSimulationBots:AuthorityUrl", $loadPlan.gameServiceUrl, "--ActiveSimulationBots:ShardId", $loadPlan.shardId) +
        @(ConvertTo-BotArguments $botSettings)
    $botProcess = Start-StackProcess "bots" $botsExe $botArguments @{ ACTIVE_SIMULATION_BOTS_SECRET = $botSecret } $runFolder $repositoryRoot
    $services = [ordered]@{ SimulationWorker = $worker; GameService = $gameService }
    Wait-Until {
        Assert-ServicesAlive $runFolder $services "while the bots joined"
        (Get-BotStatus $botsLog).Joined -ge $Bots
    } "$Bots joined bots" $botProcess $botsLog $ReadyTimeoutSeconds $runFolder
    $lostBefore = (Get-BotStatus $botsLog).SessionFailures

    Assert-LoadRequested $runFolder $owner
    $loadPath = Join-Path $runFolder "load.csv"
    $monitor = Start-LoadMonitor $loadPath $projectPath
    Write-Step "The client joins $Bots bots$(if ($Mobs) { " and $Mobs Mobs" }) and records $DurationSeconds s$(if ($route) { ' and the route' })."
    $started = [DateTime]::UtcNow
    $player = Start-Player @{
        MMORPG_BENCHMARK_ROLE = "Crowd"
        MMORPG_CROWD_MODE = "crowd"
        MMORPG_CROWD_ROUTE = $(if ($route) { "1" } else { "0" })
        MMORPG_CROWD_BOTS = "$Bots"
        MMORPG_CROWD_MOBS = "$Mobs"
        MMORPG_CROWD_SECONDS = "$DurationSeconds"
        MMORPG_CROWD_RESULTS = $runFolder
        MMORPG_CROWD_LABEL = $label
        MMORPG_CROWD_MEMORY_CYCLES = "0"
    }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (-not $player.WaitForExit(500)) {
        Assert-LoadRequested $runFolder $owner
        Assert-ServicesAlive $runFolder $services "during the run"
        if ($botProcess.HasExited) {
            throw "The bots ended during the run."
        }
        foreach ($request in @(Get-PendingCrowdRequests $runFolder)) {
            if ($request.Request -ne "sword") { throw "The client asked for '$($request.Request)', which this run does not answer." }
            Grant-RouteSword $gameServiceExe ([IO.File]::ReadAllText($request.Path)) $gameEnvironment $repositoryRoot
            Complete-CrowdRequest $request
        }
        if ($watch.Elapsed.TotalSeconds -gt $playerSeconds) {
            Save-LoadCrash $runFolder "The client did not finish within $playerSeconds s$(Get-PlayerFailure)"
            throw "The client did not finish in time."
        }
    }

    Assert-ServicesAlive $runFolder $services "during the run"
    $failedPath = Join-Path $runFolder "crowd.failed"
    # The player ends with 1 after a failed check. It ends with 0 after a passed run and when someone
    # closes its window.
    if ($player.ExitCode -notin 0, 1) {
        Save-LoadCrash $runFolder "The client crashed with exit code $($player.ExitCode)$(Get-PlayerFailure)"
        throw "The client crashed."
    }
    if (Test-Path -LiteralPath (Join-Path $runFolder "crowd.passed")) {
        $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
        Save-BackgroundLoad (ConvertFrom-UtcText $result.recordingStartUtc) ([IO.File]::GetLastWriteTimeUtc($resultPath))
        $exitCode = 0
    }
    elseif (Test-Path -LiteralPath $failedPath) {
        # The bots report every five seconds.
        Start-Sleep -Seconds 6
        $lost = (Get-BotStatus $botsLog).SessionFailures - $lostBefore
        if ($lost -gt 0) {
            # The crowd itself came apart, which says nothing about the client.
            Move-Item -LiteralPath $failedPath -Destination (Join-Path $runFolder "crowd.discarded")
            throw "$lost bots lost their connection, so the client could not finish$(Get-PlayerFailure)."
        }
        Write-Step "The client did not finish$(Get-PlayerFailure)."
        Save-BackgroundLoad $started ([DateTime]::UtcNow)
        $exitCode = 1
    }
    else {
        throw "The client ended without a result$(Get-PlayerFailure)."
    }
}
catch {
    Write-Step "The client run stopped: $($_.Exception.Message)"
}
finally {
    $cleanupFailures = Invoke-LoadCleanup @(
        {
            if ($null -ne $player -and -not $player.HasExited) {
                $player.Kill()
                $null = $player.WaitForExit(10000)
            }
        },
        { if ($null -ne $monitor) { $null = Stop-LoadMonitor $monitor } },
        { Stop-StackProcess $botProcess "ActiveSimulationBots" },
        { Stop-StackProcess $worker "SimulationWorker" },
        { Stop-StackProcess $gameService "GameService" },
        { if ($containersStarted) { Save-ContainerLog "postgres" (Join-Path $runFolder "postgres.log") } },
        { if ($containersStarted) { Save-ContainerLog "redis" (Join-Path $runFolder "redis.log") } },
        {
            if ($containersStarted -and (Invoke-Logged "docker" @("compose", "-f", $composeFile, "down") (Join-Path $runFolder "docker-compose-down.log")) -ne 0) {
                throw "The disposable stack could not be removed. See docker-compose-down.log."
            }
        }
    )
    Pop-Location
    if ($containersStarted -and $cleanupFailures.Count -eq 0) {
        Set-Content -LiteralPath (Join-Path $runFolder "cleanup-complete") -Value "ok"
    }
    foreach ($failure in $cleanupFailures) {
        Write-Step "WARNING: cleanup failed. $failure"
    }
}

exit $exitCode
