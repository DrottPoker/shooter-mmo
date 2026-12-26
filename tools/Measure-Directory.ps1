# Measure what DirectoryService carries of the traffic of many players, without the rest of the game.
param(
    [ValidateRange(100, 200000)][int]$Players = 100000,
    [ValidateRange(1, 100)][int]$Groups = 10,
    [ValidateRange(1, 50)][int]$ShardsPerGroup = 10,
    [ValidateRange(1, 4)][int]$Instances = 2,
    [ValidateRange(1, 8)][int]$Processors = 4,
    [ValidateRange(2, 600)][int]$Seconds = 30,
    # How many times the traffic of the players, one step after another until one does not hold.
    [ValidateRange(1, 1000)][int[]]$Multiples = @(1, 2, 4, 8),
    [ValidateSet("logins", "visits", "whole", "return")][string[]]$Phases = @("logins", "visits", "whole", "return"),
    # Ended logins and ended plays that are in the database from the start, this many of each.
    [ValidateRange(0, 20000000)][int]$HistoryRows = 0,
    [ValidateRange(1, 1440)][double]$VisitMinutes = 60,
    [ValidateRange(1, 10)][double]$JoinsPerVisit = 1.5,
    # The part of the private messages that goes to players who are no friends.
    [ValidateRange(0, 1)][double]$StrangerShare = 0.2,
    # Through the deployed proxy, with the Shard list and the character list at three fixed rates.
    [switch]$Proxy,
    # Let the services use slower processors too when there are too few fast ones.
    [switch]$MixedProcessors,
    # A short check that the measurement itself works needs no quiet computer.
    [switch]$AllowLowMemory
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "LoadMeasurement.ps1")
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$project = Join-Path $root "tests/Server/Mmorpg.DirectoryService.Tests"
$folder = Join-Path $root ("artifacts/directory/" + (Get-Date -Format "yyyyMMdd-HHmmss-fff"))
$compose = Get-TestCompose $root
$invariant = [Globalization.CultureInfo]::InvariantCulture
$started = $false
$settings = [ordered]@{
    PLAYERS = $Players
    GROUPS = $Groups
    SHARDS_PER_GROUP = $ShardsPerGroup
    INSTANCES = $Instances
    PROCESSORS = $Processors
    SECONDS = $Seconds
    MULTIPLES = $Multiples -join ","
    PHASES = $Phases -join ","
    HISTORY_ROWS = $HistoryRows
    VISIT_MINUTES = $VisitMinutes.ToString($invariant)
    JOINS_PER_VISIT = $JoinsPerVisit.ToString($invariant)
    STRANGER_SHARE = $StrangerShare.ToString($invariant)
    PROXY = [int]$Proxy.IsPresent
    MIXED_PROCESSORS = [int]$MixedProcessors.IsPresent
    RESULT = Join-Path $folder "directory.json"
    CONTAINER = ""
    REDIS_CONTAINER = ""
}
$previous = @{}
foreach ($name in @("MMORPG_TEST_POSTGRES", "MMORPG_TEST_REDIS") + @($settings.Keys | ForEach-Object { "MMORPG_DIRECTORY_LOAD_$_" })) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name)
}

try {
    $computer = Assert-ComputerReady 8 $AllowLowMemory.IsPresent
    if (-not $env:MMORPG_TEST_POSTGRES -and -not $env:MMORPG_TEST_REDIS) {
        Set-TestVariable $compose[2] "MMORPG_TEST_POSTGRES"
        Set-TestVariable $compose[2] "MMORPG_TEST_REDIS"
        $started = Start-TestServices $compose @("postgres", "redis")
        $settings.CONTAINER = Get-TestContainer $compose "postgres"
        $settings.REDIS_CONTAINER = Get-TestContainer $compose "redis"
    }

    Build-LoadTest $project
    $null = New-Item -ItemType Directory -Path $folder
    $computer | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $folder "computer.json")
    foreach ($name in $settings.Keys) { [Environment]::SetEnvironmentVariable("MMORPG_DIRECTORY_LOAD_$name", "$($settings[$name])") }

    $result = Invoke-LoadTest $project "MeasureDirectory" $settings.RESULT (Join-Path $folder "directory.log")
    Write-Host "$Instances instance(s) with $Processors processors each, $Players players in $Groups groups. $($settings.RESULT)"
    $result.phases | Format-Table name, held, planned, sent, failed,
        @{ Label = "slowest p99 ms"; Expression = { ($_.latencies.PSObject.Properties.Value.p99Ms | Measure-Object -Maximum).Maximum } },
        loginsPerSecond, joinsPerSecond,
        @{ Label = "processors"; Expression = { $_.processors -join " + " } }, databaseProcessors, redisProcessors,
        @{ Label = "MB"; Expression = { $_.megabytes -join " + " } },
        @{ Label = "proxy"; Expression = { $_.proxy.processors } } -AutoSize | Out-String -Width 200 | Write-Host
    $result.phases | Where-Object { -not $_.held } | ForEach-Object { Write-Host "$($_.name) did not hold: $($_.why)." }
}
finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
    if ($started) { Stop-TestServices $compose }
}
