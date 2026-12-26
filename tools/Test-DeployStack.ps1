# The smoke test of the production-like stack. It starts the stack (tools/Start-DeployStack.ps1),
# plays through it as a player does with no Development switch, then stops it in order and checks
# the stop. Exit code 0 only when every check held.
#
# The player path is tools/DeploySmokeTest, built on the bot client library. Through the TLS
# proxy, trusting the proxy's own certificate authority explicitly, it registers accounts, logs in,
# creates characters, lists the Shards, asks the Shard's group for items and content, joins, moves for
# half a minute over UDP, leaves, and logs out; it checks /health/ready of both services, that a
# forged X-Forwarded-For is limited as the real client, that the worker's routes refuse a wrong
# secret, that the calls between the services are not reachable from outside, and that the
# Development routes are absent. Then the `audit` command of the GameService image must find the
# economy of what the players did consistent, and `opening-check --audit` of the DirectoryService
# image must find that both databases tell the same.
#
# Then one process of DirectoryService, GameService and SocialService at a time goes away while a player
# stays in the world, another one asks the first two without a pause, and four friends write to each
# other: each process is stopped in order, and killed. Every question must be answered, the player in
# the world notices nothing, and every letter arrives once.
#
# The player who stays in the world through the stop sees what the stop does:
#
#   1. The worker stops while GameService answers: it writes its last checkpoint and goes offline,
#      and the player is told server_shutdown.
#   2. The second GameService process stops, and then the last one while the proxy is up: readiness
#      turns to 503 stopping first and the proxy takes it out of rotation, then it stops within its
#      grace period. The two DirectoryService processes follow in the same way.
#   3. Everything else stops, every container ended with exit code 0, and no service logged an
#      error.
#
# With two Shard Groups, which -ShardGroups 2 gives the stack, the player path runs on both, and
# `groups` of the tool plays between them while this script takes the Docker steps that it asks for:
# characters move to the other group and back with everything they have; GameService of the second
# group stops and starts while the first group plays on; the second group's database goes back to a
# backup by the steps of docs/GAME_SERVICE_MODULES.md, Restoring A Database; and the group is emptied
# and kept, as docs/DEPLOYMENT.md says under Remove A Shard Group. Both economies and all databases
# are audited after it. Without -ShardGroups the test runs with what the stack has.
#
# With two SocialService instances, which -SocialServices 2 gives the stack, the friends are on both,
# and nobody waits for a process to start. With one, which 1 goes back to, they wait for its restart.
#
# -KeepRunning runs the player path only and leaves the stack running, for a look by hand or a
# client. -RemoveVolumes removes the stack's volumes when it ends, as CI does. -NoBuild uses the
# images that are built. -Telemetry adds the export to the monitoring stack, which must run
# first. -WalkSeconds is how long the players move. The logs of every service and of the test
# go to -ResultsDirectory, below artifacts/deploy-smoke by default. docs/LOCAL_DEVELOPMENT.md
# describes it.
param(
    [switch]$NoBuild,
    [switch]$KeepRunning,
    [switch]$RemoveVolumes,
    [switch]$Telemetry,
    [int]$WalkSeconds = 30,
    [ValidateRange(0, 2)]
    [int]$ShardGroups = 0,
    [ValidateRange(0, 2)]
    [int]$SocialServices = 0,
    [string]$ResultsDirectory = ""
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "DeployStackCommon.ps1")

# Before anything runs, because the end of the test removes the stack.
if (-not (Test-DeployShardGroups $ShardGroups)) {
    exit 1
}

$groupCount = if ($ShardGroups) { $ShardGroups } else { Get-DeployShardGroups }
$socialCount = if ($SocialServices) { $SocialServices } else { Get-DeploySocialServices }
$socialInstances = @("social-service", $script:DeploySecondSocialService | Select-Object -First $socialCount)
$services = @(Get-DeployJobs $groupCount) + @(Get-DeployServices $groupCount $socialCount)
$dotnetServices = @($services | Where-Object { $_ -notin @("postgres", "redis", "proxy") -and $_ -notlike "*-init" })
$workerId = "deploy-worker-1"

if (-not $ResultsDirectory) {
    $ResultsDirectory = Join-Path $script:DeployRoot ("artifacts/deploy-smoke/" + (Get-Date).ToString("yyyyMMdd-HHmmss"))
}

New-Item -ItemType Directory -Force -Path $ResultsDirectory | Out-Null

$results = New-Object System.Collections.Generic.List[object]
$background = New-Object System.Collections.Generic.List[object]

function Add-Result([string]$Name, [bool]$Passed, [string]$Detail) {
    $results.Add([pscustomobject]@{ Name = $Name; Passed = $Passed })
    $state = if ($Passed) { "[ok]    " } else { "[FAILED]" }
    Write-Host "$state $Name`: $Detail"
}

# Runs a native command with its output on the console, and returns its exit code. Windows
# PowerShell 5.1 turns native stderr into errors under "Stop", so errors stay suspended.
function Invoke-Native([string]$FilePath, [string[]]$ArgumentList) {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & $FilePath @ArgumentList | Out-Host
        $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
}

# Reads a file that a running process still writes, without locking it.
function Read-LogText([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) {
        return ""
    }

    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        (New-Object IO.StreamReader($stream)).ReadToEnd()
    }
    finally {
        $stream.Dispose()
    }
}

# Starts the smoke test tool in the background with its output in a log file.
function Start-SmokeProcess([string]$Command, [string]$Name, [string[]]$ExtraArguments) {
    $log = Join-Path $ResultsDirectory "$Name.log"
    $errorLog = Join-Path $ResultsDirectory "$Name.err.log"
    $arguments = @("`"$smokeDll`"", $Command, "--url", $url, "--ca", "`"$ca`"", "--expected-endpoint", $workerEndpoint) + $ExtraArguments
    $process = Start-Process -FilePath "dotnet" -ArgumentList $arguments -RedirectStandardOutput $log `
        -RedirectStandardError $errorLog -PassThru -NoNewWindow
    # Reading the handle keeps the exit code available after the process ended.
    $null = $process.Handle
    $entry = [pscustomobject]@{ Name = $Name; Process = $process; Log = $log }
    $background.Add($entry)
    $entry
}

# Waits until the log of a background process holds the marker, or the process ends, or the time is up.
function Wait-Marker($Entry, [string]$Marker, [int]$Seconds) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if ((Read-LogText $Entry.Log).Contains($Marker)) {
            return $true
        }

        if ($Entry.Process.HasExited) {
            return (Read-LogText $Entry.Log).Contains($Marker)
        }

        Start-Sleep -Milliseconds 250
    }

    $false
}

# Plays through one Shard as a player does, and what a stranger meets at its group.
function Invoke-PlayerPath([string]$Name, [string]$LogName, [string[]]$ExtraArguments) {
    $lines = New-Object System.Collections.Generic.List[string]
    $arguments = @($smokeDll, "play", "--url", $url, "--ca", $ca) + $ExtraArguments
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & dotnet @arguments | ForEach-Object { $lines.Add("$_"); Write-Host $_ }
        $playExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousPreference
        [IO.File]::WriteAllText((Join-Path $ResultsDirectory "$LogName.log"), (($lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false))
    }

    Add-Result $Name ($playExit -eq 0) "tools/DeploySmokeTest play exited with code $playExit"
}

# The economy of one group: the audit command of the GameService image, as an operator runs it,
# reads every item, slot, stack, and ledger row of the database in one snapshot and must find them
# consistent. Players may be in the world, and the audit only reads.
function Test-Economy([string]$Name, [string]$LogName, [string]$Job) {
    $audit = Get-DeployComposeLines @("run", "--rm", "-T", "--no-deps", $Job, "audit") -Telemetry:$Telemetry
    [IO.File]::WriteAllText((Join-Path $ResultsDirectory "$LogName.log"), (($audit.Lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false))
    $audit.Lines | ForEach-Object { Write-Host "  $_" }
    $consistent = (($audit.Lines -join "`n").Contains("The economy is consistent."))
    Add-Result $Name ($audit.ExitCode -eq 0 -and $consistent) "audit through the GameService image exited with code $($audit.ExitCode)$(if ($consistent) { ' and found the economy consistent' } else { ' without finding the economy consistent' })"
}

# What the databases of the directory and of every group say about the same characters, plays and
# logins. A group reports the end of a play within seconds, so a difference right after the play gets
# a little time to go.
function Test-Databases([string]$Name, [string]$LogName) {
    for ($attempt = 1; $attempt -le 4; $attempt++) {
        $across = Get-DeployComposeLines @("run", "--rm", "-T", "--no-deps", "directory-migrate", "opening-check", "--audit") -Telemetry:$Telemetry
        if ($across.ExitCode -eq 0) { break }
        Start-Sleep -Seconds 5
    }

    [IO.File]::WriteAllText((Join-Path $ResultsDirectory "$LogName.log"), (($across.Lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false))
    $across.Lines | ForEach-Object { Write-Host "  $_" }
    Add-Result $Name ($across.ExitCode -eq 0) "opening-check --audit through the DirectoryService image exited with code $($across.ExitCode)"
}

# Runs one command of a Docker step, keeps its output, and fails the step when it fails. A command
# that says what is left runs again until nothing is.
function Invoke-StepCommand([string[]]$Arguments, [int]$Attempts = 1) {
    for ($attempt = 1; $attempt -le $Attempts; $attempt++) {
        if ($attempt -gt 1) { Start-Sleep -Seconds 10 }
        $result = Get-DeployComposeLines $Arguments -Telemetry:$Telemetry
        $text = "> $($Arguments -join ' ')`n" + (($result.Lines | ForEach-Object { "  $_`n" }) -join "")
        Write-Host $text
        [IO.File]::AppendAllText((Join-Path $ResultsDirectory "group-steps.log"), $text, (New-Object Text.UTF8Encoding $false))
        if ($result.ExitCode -eq 0) { return }
    }

    throw "$($Arguments -join ' ') exited with code $($result.ExitCode)"
}

# Takes one Docker step when the test with two Shard Groups asks for it, and tells it. Returns
# whether the test came that far.
function Complete-GroupStep($Entry, [string]$Step, [scriptblock]$Action) {
    if (-not (Wait-Marker $Entry "WAITING $Step" 300)) {
        Add-Result $Step $false "the test with two Shard Groups never came to this step"
        return $false
    }

    $stepWatch = [Diagnostics.Stopwatch]::StartNew()
    try {
        & $Action
        Add-Result $Step $true ("done after {0:N1} s" -f $stepWatch.Elapsed.TotalSeconds)
    }
    catch {
        Add-Result $Step $false $_.Exception.Message
    }

    # Also after a failure: the test then says what a player sees of it.
    [IO.File]::WriteAllText((Join-Path $stepsDirectory "$Step.done"), "")
    $true
}

function Test-TwoGroups {
    New-Item -ItemType Directory -Force -Path $stepsDirectory | Out-Null
    Get-ChildItem -LiteralPath $stepsDirectory -Filter "*.done" | Remove-Item -Force
    $test = Start-SmokeProcess "groups" "groups" @("--steps-directory", "`"$stepsDirectory`"")
    $steps = @(
        @{ Name = "stop-group-2"; Action = {
                Invoke-StepCommand @("stop", "game-service-group-2")
            }
        }
        @{ Name = "start-group-2"; Action = {
                Invoke-StepCommand @("up", "-d", "--no-deps", "--no-build", "--wait", "game-service-group-2")
            }
        }
        @{ Name = "back-up-group-2"; Action = {
                Invoke-StepCommand @("exec", "-T", "postgres", "pg_dump", "-U", "shooter_group_2", "-d", "shooter_group_2", "-Fc", "-f", "/tmp/group-2.dump")
            }
        }
        # The steps of docs/GAME_SERVICE_MODULES.md for a group that went back and a directory that did not.
        @{ Name = "restore-group-2"; Action = {
                Invoke-StepCommand @("run", "--rm", "-T", "directory-migrate", "close", "group-2")
                Invoke-StepCommand @("stop", "simulation-worker-group-2", "game-service-group-2")
                Invoke-StepCommand @("exec", "-T", "postgres", "dropdb", "-U", "shooter_mmo", "shooter_group_2")
                Invoke-StepCommand @("exec", "-T", "postgres", "createdb", "-U", "shooter_mmo", "-O", "shooter_group_2", "shooter_group_2")
                Invoke-StepCommand @("exec", "-T", "postgres", "pg_restore", "-U", "shooter_group_2", "-d", "shooter_group_2", "--no-owner", "/tmp/group-2.dump")
                Invoke-StepCommand @("run", "--rm", "-T", "directory-migrate", "close", "group-2")
                Invoke-StepCommand @("start", "game-service-group-2", "simulation-worker-group-2")
                Invoke-StepCommand @("run", "--rm", "-T", "directory-migrate", "opening-check") -Attempts 12
            }
        }
        @{ Name = "empty-group-2"; Action = {
                Invoke-StepCommand @("run", "--rm", "-T", "directory-migrate", "empty-group", "group-2", "group-1") -Attempts 12
            }
        }
        @{ Name = "keep-group-2"; Action = {
                Invoke-StepCommand @("run", "--rm", "-T", "directory-migrate", "keep-group", "group-2")
            }
        }
    )
    foreach ($step in $steps) {
        if (-not (Complete-GroupStep $test $step.Name $step.Action)) { break }
    }

    $null = $test.Process.WaitForExit(240000)
    Write-Host (Read-LogText $test.Log)
    Add-Result "two Shard Groups" ($test.Process.HasExited -and $test.Process.ExitCode -eq 0) $(if ($test.Process.HasExited) { "tools/DeploySmokeTest groups exited with code $($test.Process.ExitCode)" } else { "tools/DeploySmokeTest groups did not end" })
}

function Save-ServiceLogs {
    foreach ($service in $services) {
        $result = Get-DeployComposeLines @("logs", "--no-color", "--no-log-prefix", $service) -Telemetry:$Telemetry
        [IO.File]::WriteAllText((Join-Path $ResultsDirectory "$service.log"), (($result.Lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false))
    }
}

function Get-ServiceLog([string]$Service) {
    Read-LogText (Join-Path $ResultsDirectory "$Service.log")
}

# The lines of a log that mean an error: the console logger's fail and crit levels for the .NET
# services; the error level of Caddy's own log, without its access log, which records every 5xx
# answer, and without the one error that the stop provokes on purpose, the proxy's own answer
# "no upstreams available" to the watcher after it took a service out of rotation; and
# PostgreSQL's ERROR, FATAL, and PANIC.
function Get-ErrorLines([string]$Service) {
    $lines = @((Get-ServiceLog $Service) -split "`n" | Where-Object { $_ })
    if ($dotnetServices -contains $Service) {
        return @($lines | Where-Object { $_ -match '^(fail|crit):' })
    }

    if ($Service -eq "proxy") {
        return @($lines | Where-Object {
                $entry = $null
                try { $entry = $_ | ConvertFrom-Json } catch { }
                $entry -and $entry.level -in @("error", "fatal", "panic") -and "$($entry.logger)" -notlike "http.log.access*" -and
                -not ("$($entry.logger)" -like "http.log.error*" -and ($entry.msg -eq "no upstreams available" -or
                    # Nobody else can take a player while the only SocialService is away. An instance
                    # that is there and does not answer is still an error.
                    ($socialCount -eq 1 -and $entry.request.uri -eq "/social" -and
                        $entry.msg -match 'dial tcp|connection reset|EOF')))
            })
    }

    if ($Service -eq "postgres") {
        # Every service has stopped before the database does, so only the health question of its own
        # container can still meet a database that is shutting down.
        return @($lines | Where-Object { $_ -match '\b(ERROR|FATAL|PANIC):' -and
                $_ -notmatch 'FATAL:\s+the database system is shutting down' })
    }

    @()
}

function Test-FriendsDivided([string]$Name) {
    $divided = Get-DeployComposeLines @("exec", "-T", "postgres", "psql", "-U", "shooter_mmo", "-d", "shooter_social", "-tAc", "select count(distinct instance) from connections") -Telemetry:$Telemetry
    $count = "$($divided.Lines -join '')".Trim()
    Add-Result $Name ($count -eq "$socialCount") "the friends are connected to $count of $socialCount SocialService instances"
}

$smokeProject = Join-Path $script:DeployRoot "tools/DeploySmokeTest/Mmorpg.Tools.DeploySmokeTest.csproj"
$smokeDll = Join-Path $script:DeployRoot "tools/DeploySmokeTest/bin/Release/net10.0/Mmorpg.Tools.DeploySmokeTest.dll"
$endpoints = Get-DeployEndpoints
$url = $endpoints.Url
$workerEndpoint = $endpoints.Worker
$ca = Get-DeployCaPath
$stepsDirectory = Join-Path $ResultsDirectory "steps"
$stackStarted = $false

try {
    if (-not (Test-DeployDocker)) {
        throw "Docker Compose is not available. Start Docker Desktop, or install the Compose plugin."
    }

    Write-DeployStep "Building the smoke test tool."
    if ((Invoke-Native "dotnet" @("restore", $smokeProject, "--locked-mode")) -ne 0 -or
        (Invoke-Native "dotnet" @("build", $smokeProject, "--configuration", "Release", "--no-restore")) -ne 0) {
        throw "The smoke test tool did not build."
    }

    $startArguments = @{ NoBuild = [bool]$NoBuild; Telemetry = [bool]$Telemetry; ShardGroups = $ShardGroups; SocialServices = $SocialServices }
    & (Join-Path $PSScriptRoot "Start-DeployStack.ps1") @startArguments
    $stackStarted = $true
    if ($LASTEXITCODE -ne 0) {
        throw "The stack did not start."
    }

    if (-not (Test-Path -LiteralPath $ca)) {
        throw "The proxy's root certificate is missing at $ca."
    }

    # A player who stays in the world through the stop, joined before the player path begins.
    $hold = $null
    if (-not $KeepRunning) {
        Write-DeployStep "A player joins and stays in the world."
        $hold = Start-SmokeProcess "hold" "hold" @("--timeout-seconds", "2700")
        $holding = Wait-Marker $hold "HOLDING" 90
        Add-Result "player in the world" $holding "the hold player joined through the proxy and the worker"
    }

    Write-DeployStep "The player path."
    Invoke-PlayerPath "player path" "play" @("--expected-endpoint", $workerEndpoint, "--walk-seconds", "$WalkSeconds", "--worker-id", $workerId)
    if ($groupCount -eq 2) {
        Write-DeployStep "The player path in the second Shard Group."
        Invoke-PlayerPath "player path in the second group" "play-group-2" @("--shard", "group-2-shard-1", "--expected-endpoint", $endpoints.SecondWorker, "--walk-seconds", "$WalkSeconds", "--worker-id", "deploy-worker-2", "--accounts", "1")
    }

    Write-DeployStep "The economy audit."
    Test-Economy "economy audit" "audit" "migrate"
    Write-DeployStep "The audit across the databases."
    Test-Databases "the databases agree" "opening-check"

    if (-not $KeepRunning -and $groupCount -eq 2) {
        Write-DeployStep "Players between two Shard Groups."
        Test-TwoGroups
        Write-DeployStep "The audits after it."
        Test-Economy "economy audit of the first group after the moves" "audit-after-group-1" "migrate"
        Test-Economy "economy audit of the second group after the moves" "audit-after-group-2" "migrate-group-2"
        Test-Databases "the databases agree after the moves" "opening-check-after"
    }

    if (-not $KeepRunning) {
        Write-DeployStep "One process of DirectoryService, GameService and SocialService at a time goes away."
        $stopFile = Join-Path $ResultsDirectory "steady.stop"
        $steady = Start-SmokeProcess "steady" "steady" @("--timeout-seconds", "900", "--stop-file", "`"$stopFile`"")
        $asking = Wait-Marker $steady "ASKING" 90
        Add-Result "player asking" $asking "a player asks both services without a pause"

        $socialStopFile = Join-Path $ResultsDirectory "social.stop"
        $longestAway = if ($socialCount -eq 2) { 15 } else { 60 }
        $social = Start-SmokeProcess "social" "social" @("--timeout-seconds", "900", "--stop-file", "`"$socialStopFile`"", "--longest-away-seconds", "$longestAway")
        $writing = Wait-Marker $social "WRITING" 240
        Add-Result "friends writing" $writing "four friends see each other online and write to each other"
        Test-FriendsDivided "friends on every instance"

        # The proxy keeps the player on one process and nothing outside says on which, so each of
        # them is both stopped and killed.
        $watch = [Diagnostics.Stopwatch]::StartNew()
        foreach ($way in "stop", "kill") {
            foreach ($service in @("directory-service", "directory-service-2", "game-service", "game-service-2") + $socialInstances) {
                if ($socialInstances -contains $service -and $socialCount -gt 1) {
                    # Those of the instance that went away before are all on the other one.
                    $spreadFile = "$socialStopFile.spread"
                    [IO.File]::WriteAllText($spreadFile, "")
                    for ($waited = 0; $waited -lt 120 -and (Test-Path -LiteralPath $spreadFile); $waited++) { Start-Sleep -Milliseconds 500 }
                    Test-FriendsDivided "friends before $service $way"
                }

                $watch.Restart()
                $gone = (Invoke-DeployCompose @($way, $service) -Telemetry:$Telemetry) -eq 0
                if ($way -eq "kill") { Start-Sleep -Seconds 4 }
                $returned = (Invoke-DeployCompose @("up", "-d", "--no-deps", "--no-build", "--wait", $service) -Telemetry:$Telemetry) -eq 0
                $what = if ($way -eq "stop") { "stopped in order" } else { "was killed" }
                Add-Result "$service $way" ($gone -and $returned) ("$service $what and was healthy again after {0:N1} s" -f $watch.Elapsed.TotalSeconds)

                # The proxy gives the returned process requests again within one interval of its health check.
                Start-Sleep -Seconds 4
            }
        }

        [IO.File]::WriteAllText($stopFile, "")
        $null = $steady.Process.WaitForExit(30000)
        $answered = [regex]::Match((Read-LogText $steady.Log), "every question answered: ([^\r\n]*)")
        Add-Result "no question unanswered" ($steady.Process.HasExited -and $steady.Process.ExitCode -eq 0) $answered.Groups[1].Value

        [IO.File]::WriteAllText($socialStopFile, "")
        $null = $social.Process.WaitForExit(180000)
        Write-Host (Read-LogText $social.Log)
        Add-Result "no letter lost" ($social.Process.HasExited -and $social.Process.ExitCode -eq 0) $(if ($social.Process.HasExited) { "tools/DeploySmokeTest social exited with code $($social.Process.ExitCode)" } else { "tools/DeploySmokeTest social did not end" })

        Write-DeployStep "The orderly stop."
        $holdAlive = $hold -and -not $hold.Process.HasExited
        Add-Result "player still in the world" $holdAlive "the hold player is still connected before the stop"

        # 1. The worker, while GameService still answers.
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $workerStop = Invoke-DeployCompose @("stop", "simulation-worker") -Telemetry:$Telemetry
        Add-Result "worker stop" ($workerStop -eq 0) ("docker compose stop took {0:N1} s" -f $watch.Elapsed.TotalSeconds)
        if ($hold) {
            $null = $hold.Process.WaitForExit(30000)
            $holdLog = Read-LogText $hold.Log
            Add-Result "player told of the stop" ($hold.Process.HasExited -and $hold.Process.ExitCode -eq 0 -and $holdLog.Contains("ENDED server_shutdown")) "the hold player ended with the worker's server_shutdown"
        }

        # The second group, while its proxy and the directory still answer.
        if ($groupCount -eq 2) {
            foreach ($service in $script:DeploySecondGroupServices | Sort-Object -Descending) {
                $groupStop = Invoke-DeployCompose @("stop", $service) -Telemetry:$Telemetry
                Add-Result "$service stop" ($groupStop -eq 0) "docker compose stop ended $service"
            }
        }

        # 2. The second process of a service, and then the last one, while the proxy is up and a
        # watcher asks it for readiness: GameService first, which reports to the directory to the end.
        foreach ($stopping in @{ Service = "game-service"; Name = "GameService" }, @{ Service = "directory-service"; Name = "DirectoryService" }) {
            $service = $stopping.Service
            $secondStop = Invoke-DeployCompose @("stop", "$service-2") -Telemetry:$Telemetry
            Add-Result "$service-2 stop" ($secondStop -eq 0) "docker compose stop ended $service-2"
            $watcher = Start-SmokeProcess "watch-ready" "watch-ready-$service" @("--timeout-seconds", "120", "--service", $stopping.Name)
            $watching = Wait-Marker $watcher "WATCHING" 30
            Add-Result "$service readiness watched" $watching "the watcher saw $($stopping.Name) ready through the proxy"
            $watch.Restart()
            $lastStop = Invoke-DeployCompose @("stop", $service) -Telemetry:$Telemetry
            Add-Result "$service stop" ($lastStop -eq 0 -and $watch.Elapsed.TotalSeconds -lt 45) ("docker compose stop took {0:N1} s, inside its 45 s grace period" -f $watch.Elapsed.TotalSeconds)
            $null = $watcher.Process.WaitForExit(60000)
            $watchLog = Read-LogText $watcher.Log
            $unready = [regex]::Match($watchLog, "unready first: ([^\r\n]*)")
            $rotation = [regex]::Match($watchLog, "out of rotation after it was unready: ([^\r\n]*)")
            Add-Result "$service unready first" ($watcher.Process.HasExited -and $watcher.Process.ExitCode -eq 0) ("$($unready.Groups[1].Value); $($rotation.Groups[1].Value)")
        }

        # 3. The rest, in Compose's order.
        $restStop = Invoke-DeployCompose @("stop") -Telemetry:$Telemetry
        Add-Result "stack stop" ($restStop -eq 0) "docker compose stop ended every remaining container"
    }
}
catch {
    Add-Result "run" $false $_.Exception.Message
}
finally {
    foreach ($entry in $background) {
        if (-not $entry.Process.HasExited) {
            Stop-Process -Id $entry.Process.Id -Force -ErrorAction SilentlyContinue
        }
    }

    if ($stackStarted) {
        Save-ServiceLogs
    }
}

if ($stackStarted -and -not $KeepRunning) {
    # What the logs and the exit codes say about the stop.
    $workerLog = Get-ServiceLog "simulation-worker"
    $checkpoint = [regex]::Match($workerLog, "Saved the place and vitals of (\d+) of (\d+) players at shutdown")
    Add-Result "worker checkpoint" ($checkpoint.Success -and $checkpoint.Groups[1].Value -eq $checkpoint.Groups[2].Value -and [int]$checkpoint.Groups[2].Value -gt 0) (
        $(if ($checkpoint.Success) { "the worker saved $($checkpoint.Groups[1].Value) of $($checkpoint.Groups[2].Value) players in its last checkpoint" } else { "the worker logged no last checkpoint" }))
    Add-Result "worker offline" $workerLog.Contains("was marked offline") "the worker told GameService that it went offline"
    if ($groupCount -eq 2) {
        Add-Result "worker of the second group offline" (Get-ServiceLog "simulation-worker-group-2").Contains("was marked offline") "the worker told GameService of its group that it went offline"
    }

    Add-Result "game service drain" (Get-ServiceLog "game-service").Contains("GameService is stopping: readiness reports stopping") "GameService logged that readiness turned to stopping and that it kept serving"
    Add-Result "directory service drain" (Get-ServiceLog "directory-service").Contains("DirectoryService is stopping: readiness reports stopping") "DirectoryService logged that readiness turned to stopping and that it kept serving"
    foreach ($service in $socialInstances) {
        Add-Result "$service drain" (Get-ServiceLog $service).Contains("SocialService is stopping: readiness reports stopping") "SocialService logged that readiness turned to stopping and that it kept serving"
    }

    foreach ($service in $services) {
        $errorLines = @(Get-ErrorLines $service)
        Add-Result "no errors in $service" ($errorLines.Count -eq 0) $(if ($errorLines.Count -eq 0) { "no error in its log" } else { "$($errorLines.Count) error lines, the first: $($errorLines[0])" })
    }

    $containers = @(Get-DeployContainers -Telemetry:$Telemetry)
    $notClean = @($containers | Where-Object { $_.State -ne "exited" -or $_.ExitCode -ne 0 })
    Add-Result "clean exit codes" ($containers.Count -eq $services.Count -and $notClean.Count -eq 0) $(if ($notClean.Count -eq 0) { "every one of $($containers.Count) containers ended with exit code 0" } else { "not clean: " + (($notClean | ForEach-Object { "$($_.Service) $($_.State) $($_.ExitCode)" }) -join ", ") })
}

if (-not $KeepRunning) {
    # Also after a start that failed, so no container of the stack is left behind.
    $removal = @{ RemoveVolumes = [bool]$RemoveVolumes }
    & (Join-Path $PSScriptRoot "Stop-DeployStack.ps1") @removal | Out-Host
}
else {
    Write-DeployStep "The stack keeps running: $url, and tools/Stop-DeployStack.ps1 stops it."
}

Write-Host ""
$failed = @($results | Where-Object { -not $_.Passed })
Write-Host "Logs: $ResultsDirectory"
if ($failed.Count -gt 0) {
    Write-Host "Result: $($failed.Count) of $($results.Count) checks failed: $(($failed | ForEach-Object { $_.Name }) -join ', ')"
    exit 1
}

Write-Host "Result: every one of $($results.Count) checks passed"
exit 0
