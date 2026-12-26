# Windows development stack. Run without arguments to start, or use Stop Social
# and Start Social around a change. Versions returns the managed build identities.
# Only stop processes started by this checkout.
param(
    [ValidateSet("Start", "Stop", "Status", "Versions")]
    [string]$Action = "Start",
    [ValidateSet("All", "Social", "DirectoryService", "GameService", "GameService-2", "SocialService", "SocialService-2", "Group-2")]
    [string]$Target = "All",
    # Two starts a second GameService on the same database, which the workers and DirectoryService
    # know, so either of them can stop while the World plays on. The client gets the first only.
    [ValidateRange(1, 2)]
    [int]$GameServices = 1,
    # Two starts a second Shard Group: a GameService with a database of its own and one worker. The
    # target Group-2 stops and starts it alone, and the first group plays on.
    [ValidateRange(1, 2)]
    [int]$ShardGroups = 1,
    # Two starts a second SocialService on the same database, so either of them can stop while the
    # players of both write to each other. The client connects to the first only.
    [ValidateRange(1, 2)]
    [int]$SocialServices = 1
)

$ErrorActionPreference = "Stop"
$StackStepPrefix = "local"
. (Join-Path $PSScriptRoot "LocalStackCommon.ps1")
. (Join-Path $PSScriptRoot "DeployStackCommon.ps1")
. (Join-Path $PSScriptRoot "LocalDatabase.ps1")
. (Join-Path $PSScriptRoot "ci/ReleaseVersions.ps1")
$root = Split-Path $PSScriptRoot -Parent
$run = Join-Path $root "artifacts/local-stack"
$directoryUrl = "http://localhost:5000"
$services = @(
    @{ Name = "DirectoryService"; Project = "DirectoryService"; Port = 5000; Url = $directoryUrl }
    @{ Name = "GameService"; Project = "GameService"; Port = 5020; Url = "http://localhost:5020" }
    @{ Name = "GameService-2"; Project = "GameService"; Port = 5021; Url = "http://localhost:5021" }
    @{ Name = "GameService-Group-2"; Project = "GameService"; Port = 5030; Url = "http://localhost:5030"; Group = 2 }
    @{ Name = "SimulationWorker"; Project = "SimulationWorker"; Port = 27015; Shard = "local-shard-1" }
    @{ Name = "StressArena"; Project = "SimulationWorker"; Port = 27016; Shard = "local-shard-2" }
    @{ Name = "SimulationWorker-Group-2"; Project = "SimulationWorker"; Port = 27017; Shard = "group-2-shard-1"; Group = 2 }
    @{ Name = "SocialService"; Project = "SocialService"; Port = 5010; Url = "http://localhost:5010" }
    @{ Name = "SocialService-2"; Project = "SocialService"; Port = 5011; Url = "http://localhost:5011" }
)
foreach ($service in $services) {
    $service.Output = Join-Path $run $service.Name
    $service.Exe = Join-Path $service.Output "Mmorpg.$($service.Project).exe"
    $service.Record = Join-Path $run "$($service.Name).json"
}
$everyService = $services
# A second process of a service belongs to the stack when it is asked for, and from then until it is stopped.
foreach ($second in @{ Name = "GameService-2"; Asked = $GameServices }, @{ Name = "SocialService-2"; Asked = $SocialServices }) {
    if ($second.Asked -lt 2 -and $Target -ne $second.Name -and
        -not (Test-Path -LiteralPath (Join-Path $run "$($second.Name).json"))) {
        $services = @($services | Where-Object { $_.Name -ne $second.Name })
    }
}
# The second group too, and it stays while DirectoryService knows it, also when it is stopped alone.
$directoryRecord = Join-Path $run "DirectoryService.json"
if ($Target -eq "Group-2" -or @($everyService | Where-Object { $_.Group -and (Test-Path -LiteralPath $_.Record) }).Count -gt 0 -or
    ((Test-Path -LiteralPath $directoryRecord) -and (Get-Content -Raw -LiteralPath $directoryRecord | ConvertFrom-Json).ShardGroups -eq 2)) {
    $ShardGroups = 2
}
if ($ShardGroups -lt 2) { $services = @($services | Where-Object { -not $_.Group }) }
$gameUrls = @($services | Where-Object { $_.Project -eq "GameService" -and -not $_.Group } | ForEach-Object { $_.Url })
$hasTwoSocialServices = @($services | Where-Object { $_.Project -eq "SocialService" }).Count -gt 1
if ($Target -eq "Social") {
    $services = @($services | Where-Object { $_.Project -eq "SocialService" })
}
elseif ($Target -eq "Group-2") {
    $services = @($services | Where-Object { $_.Group })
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
    # The directory hears of a Shard from its group, so its list says that all three work together.
    if ($Service.Shard) { return Test-ShardOnline $directoryUrl $Service.Shard }
    Test-HttpReady "$($Service.Url)/health/ready"
}

# A SocialService that runs, and that DirectoryService does not answer.
function Test-LocalDirectoryRefused($Service) {
    $Service.Project -eq "SocialService" -and (Test-HttpReady "$($Service.Url)/health/live") -and
        -not (Test-HttpReady "$($Service.Url)/health/game")
}

# A running SocialService is ready again a moment after the DirectoryService that this start brought back.
function Test-LocalReadySoon($Service) {
    $deadline = (Get-Date).AddSeconds($(if ($Service.Project -eq "SocialService") { 15 } else { 0 }))
    while (-not (Test-LocalReady $Service)) {
        if ((Get-Date) -ge $deadline) { return $false }
        Start-Sleep -Milliseconds 500
    }
    $true
}

# Builds a service into its own folder of the run and returns the commit that it is from.
function Build-LocalService($Service) {
    Write-Step "Building $($Service.Name)."
    $buildLog = Join-Path $run "$($Service.Name).build.log"
    $revision = Get-CleanReleaseCommit $root
    if ((Invoke-Logged "dotnet" @("build", "src/Server/$($Service.Project)", "-o", $Service.Output, "-v", "q") $buildLog) -ne 0) {
        throw "Building $($Service.Name) failed. See $buildLog."
    }
    if ($revision -cne (Get-CleanReleaseCommit $root)) { $revision = 'unknown' }
    $revision
}

# Runs a command of a service that was built, such as migrate, and returns its exit code and its log.
function Invoke-LocalServiceCommand($Service, [string]$Command, [hashtable]$Environment = @{}) {
    $log = Join-Path $run "$($Service.Name).$Command.log"
    $all = @{ DOTNET_ENVIRONMENT = "Development"; ASPNETCORE_ENVIRONMENT = "Development" } + $Environment
    $exitCode = Invoke-WithEnvironment $all { Invoke-Logged $Service.Exe @($Command) $log }
    [pscustomobject]@{ ExitCode = $exitCode; Log = $log }
}

# The services of the stack that run, and whoever else holds one of its ports. A GameService from
# before DirectoryService holds port 5000.
function Get-LocalRunningNames {
    foreach ($service in $everyService) {
        $process = Get-LocalProcess $service
        $listener = Get-LocalListener $service
        if ($process) { "$($service.Name) (PID $($process.Id))" }
        elseif ($listener) { "the process $($listener.OwningProcess) on port $($service.Port)" }
    }
}

# Moves the accounts of a game from before into the directory's database, before any service starts.
function Import-LocalAccounts {
    $settings = [IO.File]::ReadAllText((Join-Path $root ".env"))
    $connections = Get-LocalConnections $settings
    $game = $connections.Game
    $directory = $connections.Directory
    if (-not $game -or -not $directory) {
        Write-Step "A custom database is configured, so nobody checks here whether the game's accounts have moved. GameService refuses to start when they have not. $ImportHelp"
        return
    }

    $server = New-LocalServer $root
    $directoryService = $everyService | Where-Object { $_.Name -eq "DirectoryService" }
    $gameService = $everyService | Where-Object { $_.Name -eq "GameService" }
    Invoke-DirectoryImport @{
        ReadState = { Read-DirectoryImportState $server $game $directory }
        FindRunning = { Get-LocalRunningNames }
        Dump = {
            Save-LocalDatabaseDump $server $game (Join-Path $root "artifacts/database-backups") `
                "$game-before-directory-$([DateTime]::Now.ToString('yyyyMMdd-HHmmss')).dump"
        }
        MigrateGame = {
            # It ends with an error at the migration that drops the accounts, which waits for the
            # import. Invoke-DirectoryImport checks how far it came.
            $null = Build-LocalService $gameService
            (Invoke-LocalServiceCommand $gameService "migrate").Log
        }
        MigrateDirectory = {
            $null = Build-LocalService $directoryService
            $result = Invoke-LocalServiceCommand $directoryService "migrate"
            if ($result.ExitCode -ne 0) { throw "DirectoryService migrate exited with code $($result.ExitCode). See $($result.Log)." }
        }
        Import = {
            $result = Invoke-LocalServiceCommand $directoryService "import" @{ Import__GameDatabase = $connections.Postgres }
            Write-LogTail $result.Log
            if ($result.ExitCode -ne 0) { throw "DirectoryService import exited with code $($result.ExitCode). See $($result.Log)." }
        }
    }
}

# What the second Shard Group and the DirectoryService that knows it have instead of the settings of a
# game with one group.
function Get-SecondGroupEnvironment($Service) {
    $settings = [IO.File]::ReadAllText((Join-Path $root ".env"))
    $game = $everyService | Where-Object { $_.Name -eq "GameService-Group-2" }
    $secret = Get-LocalSetting $settings "LOCAL_GROUP_2_SECRET"
    if ($Service.Name -eq "DirectoryService") {
        @{
            "ShardGroups__group-2__ServiceAddresses" = $game.Url
            "ShardGroups__group-2__PublicAddress" = $game.Url
            "ServiceAuthentication__ShardGroups__group-2" = $secret
        }
    }
    elseif ($Service.Name -eq $game.Name) {
        # Both Shards of the settings get a name of their own, because a Shard belongs to one group.
        @{
            Directory__ShardGroupId = "group-2"
            Directory__Secret = $secret
            ConnectionStrings__Postgres = Get-LocalSetting $settings "ConnectionStrings__Group2"
            Simulation__Topology__Shards__0__Id = "group-2-shard-1"
            Simulation__Topology__Shards__0__DisplayName = "Group 2 Shard 1"
            Simulation__Topology__Shards__1__Id = "group-2-shard-2"
            Simulation__Topology__Shards__1__DisplayName = "Group 2 Shard 2"
        }
    }
    elseif ($Service.Group) {
        @{
            SimulationWorker__GameServiceBaseUrl = $game.Url
            SIMULATION_WORKER_ID = "group-2-simulation-worker-1"
            SIMULATION_SHARD_ID = $Service.Shard
            SIMULATION_WORKER_UDP_PORT = "$($Service.Port)"
            SIMULATION_WORKER_ADVERTISED_UDP_PORT = "$($Service.Port)"
        }
    }
    else { @{} }
}

function Start-LocalService($Service) {
    $name = $Service.Name
    $process = Get-LocalProcess $Service
    if (-not $process) {
        $listener = Get-LocalListener $Service
        if ($listener) {
            throw "$name port $($Service.Port) belongs to unmanaged process $($listener.OwningProcess). It was left running."
        }

        $revision = Build-LocalService $Service
        $environment = @{ DOTNET_ENVIRONMENT = "Development"; ASPNETCORE_ENVIRONMENT = "Development" }
        if ($Service.Url) { $environment.ASPNETCORE_URLS = $Service.Url }
        if ($gameUrls.Count -gt 1 -and -not $Service.Group) {
            $environment.SimulationWorker__GameServiceBaseUrl = $gameUrls -join ";"
            $environment["ShardGroups__group-1__ServiceAddresses"] = $gameUrls -join ";"
            # The development bots live in the memory of one process, so GameService refuses them.
            $environment.DevelopmentSimulationBots__Enabled = "false"
            # As in a deployment, a stopping process still answers until the callers have noticed.
            $environment.Http__ShutdownDrainSeconds = "5"
        }
        if ($hasTwoSocialServices -and $Service.Project -eq "SocialService") { $environment.Http__ShutdownDrainSeconds = "5" }
        if ($name -eq "StressArena") {
            $profiles = Get-Content "src/Server/$($Service.Project)/Properties/launchSettings.json" -Raw | ConvertFrom-Json
            foreach ($setting in $profiles.profiles.StressArena.environmentVariables.PSObject.Properties) {
                $environment[$setting.Name] = $setting.Value
            }
        }

        if ($ShardGroups -gt 1) { $environment += Get-SecondGroupEnvironment $Service }

        $process = Start-StackProcess $name $Service.Exe @() $environment $run $root
        try {
            @{ Id = $process.Id; Start = $process.StartTime.ToFileTimeUtc(); Revision = $revision; GameServices = $gameUrls.Count; ShardGroups = $ShardGroups } |
                ConvertTo-Json | Set-Content -LiteralPath $Service.Record
            if ($Service.Project -eq "SocialService") {
                # It is not ready without DirectoryService, so ask first what tells the two apart.
                Wait-Until { Test-HttpReady "$($Service.Url)/health/live" } "$name start" $process $null 150 $run
                Wait-Until { Test-HttpReady "$($Service.Url)/health/game" } "$name authentication with DirectoryService" $process $null 10 $run
            }
            Wait-Until {
                (Get-LocalListener $Service).OwningProcess -eq $process.Id -and (Test-LocalReady $Service)
            } "$name readiness" $process $null 150 $run
        }
        catch {
            Stop-StackProcess $process $name
            if ($process.HasExited -and (Test-Path -LiteralPath $Service.Record)) {
                Remove-Item -LiteralPath $Service.Record
            }
            throw
        }
    }
    elseif ((Get-LocalListener $Service).OwningProcess -ne $process.Id -or -not (Test-LocalReadySoon $Service) -or
        (Test-LocalDirectoryRefused $Service)) {
        if (Test-LocalDirectoryRefused $Service) {
            throw "The running $name cannot authenticate with DirectoryService. Check the shared key and $run."
        }
        throw "$name is running but not ready. See $run."
    }
    elseif ($name -eq "DirectoryService" -and $ShardGroups -gt 1 -and
        (Get-Content -Raw -LiteralPath $Service.Record | ConvertFrom-Json).ShardGroups -ne $ShardGroups) {
        throw "$name was started for one Shard Group. Stop the stack, then start it with -ShardGroups 2."
    }
    elseif (-not $Service.Group -and $name -ne "GameService-2" -and $Service.Project -ne "SocialService" -and $gameUrls.Count -gt 1 -and
        (Get-Content -Raw -LiteralPath $Service.Record | ConvertFrom-Json).GameServices -ne $gameUrls.Count) {
        throw "$name was started for one GameService. Stop the stack, then start it with -GameServices 2."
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
        & (Join-Path $PSScriptRoot "Initialize-ServiceDatabases.ps1") -ShardGroups $ShardGroups
        Import-LocalAccounts
    }
    if ($Action -eq "Stop") { [array]::Reverse($services) }
    foreach ($service in $services) {
        $name = $service.Name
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
        elseif (Test-LocalDirectoryRefused $service) { Write-Step "$name cannot authenticate with DirectoryService." }
        elseif (-not (Test-LocalReady $service)) { Write-Step "$name not ready." }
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
