# Runs the three playing tiers serially on the same disposable stack ports.
# Rebuild the table from three saved runs with -ReportFrom <folder>,<folder>,<folder>.
[CmdletBinding(DefaultParameterSetName = "Run")]
param(
    [Parameter(ParameterSetName = "Run")]
    [switch]$Plan,
    [Parameter(ParameterSetName = "Report", Mandatory = $true)]
    [string[]]$ReportFrom
)

$ErrorActionPreference = "Stop"
$tiers = @(250, 500, 1000)
$folders = @()
$status = 0
if ($ReportFrom) {
    $folders = @($ReportFrom | ForEach-Object { $_.Split(",") })
}
else {
    foreach ($count in $tiers) {
        $directory = $null
        & (Join-Path $PSScriptRoot "Test-Load.ps1") -Scenario "playing-$count" -Plan:$Plan -RunDirectory ([ref]$directory)
        if ($LASTEXITCODE -ge 2) {
            exit $LASTEXITCODE
        }
        $status = [Math]::Max($status, $LASTEXITCODE)
        $folders += $directory
    }
    if ($Plan) { exit $status }
}

function Format-Number([double]$Value) {
    $Value.ToString("0.00", [Globalization.CultureInfo]::InvariantCulture)
}

$runs = @{}
foreach ($directory in $folders) {
    $summary = Get-Content -Raw -LiteralPath (Join-Path $directory "summary.json") | ConvertFrom-Json
    $report = Get-Content -Raw -LiteralPath (Join-Path $directory "generator-report.json") | ConvertFrom-Json
    $count = [int]$summary.bots
    if ($count -notin $tiers -or $runs.ContainsKey($count) -or $summary.scenario -ne "playing-$count" -or
        $summary.mode -ne "full-stack" -or $summary.workload -ne "playing" -or $summary.steadySeconds -ne 300 -or
        ($summary.network -and $summary.network.profile -ne "none") -or $report.bots.requestedBots -ne $count) {
        throw "Expected one direct 300-second run of each playing tier. Check '$directory'."
    }
    $runs[$count] = @{ Summary = $summary; Report = $report; Folder = (Resolve-Path -LiteralPath $directory).Path }
}
if ($runs.Count -ne $tiers.Count) { throw "Supply all three playing tiers." }

$latency = @(
    "| Bots | Result | Joined | Tick p99 ms | Input ack p99 ms | Moving p5 Hz | Poll delay p99 ms |"
    "| ---: | :--- | ---: | ---: | ---: | ---: | ---: |"
)
$activity = @(
    "| Bots | Heavy Strike | Mend | Gather yields | Vendor sales | Short steps | Approaches | Retreats |"
    "| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |"
)
$phases = @(
    "| Bots | Worker busy % | Server KiB/s per bot | Largest tick phase | Second |"
    "| ---: | ---: | ---: | :--- | :--- |"
)
$sources = @()
foreach ($count in $tiers) {
    $run = $runs[$count]
    $summary = $run.Summary
    $numbers = $summary.keyNumbers
    $bots = $run.Report.bots
    $actions = $run.Report.gameplay.operations
    $moves = $run.Report.playing.steadyCounters
    $strike = [int]$actions.'ability.heavy_strike'.successes
    $mend = [int]$actions.'ability.mend'.successes
    $result = $summary.result
    # The generator writes an initial verdict before Test-Load judges the service logs.
    if (!$run.Report.serviceLogs -or $result -ne "passed" -or !$summary.verdict -or
        @($summary.verdict | Where-Object { !$_.passed }).Count -gt 0 -or
        $bots.joinedBots -ne $count -or $bots.completedBots -ne $count -or $bots.failedBots -ne 0) {
        $result = "FAILED"
        $status = 1
    }
    elseif (!$strike -or !$mend -or !$moves.walkerRepositions -or !$moves.gatherYields -or !$moves.vendorSales) {
        $result = "Missing activity"
        $status = 1
    }
    $latency += "| $count | $result | $($bots.joinedBots) | $(Format-Number $numbers.workerTickP99Ms) | $(Format-Number $numbers.inputAckP99Ms) | $(Format-Number $numbers.remoteUpdateRateP5Hz) | $(Format-Number $numbers.generatorPollLatenessP99Ms) |"
    $activity += "| $count | $strike | $mend | $($moves.gatherYields) | $($moves.vendorSales) | $($moves.walkerRepositions) | $($moves.walkerApproaches) | $($moves.walkerRetreats) |"
    $costs = @($summary.workerWorstInterval.slowestPhases | Sort-Object msPerSecond -Descending |
        Select-Object -First 2 | ForEach-Object { "$($_.name) $(Format-Number $_.msPerSecond)" })
    $phases += "| $count | $(Format-Number $numbers.workerLoopBusyAveragePercent) | $(Format-Number ($numbers.bytesOutPerBotPerSecond / 1KB)) | $($costs[0]) | $($costs[1]) |"
    $sources += "- $count bots at $($summary.commit) (dirty tree $($summary.treeDirty)) in $($run.Folder)"
}

$heading = if ($status) { "Playing scale failed" } else { "Playing scale passed through $($tiers[-1]) bots" }
$lines = @("# $heading", "", "Full stack, 300 seconds at each population, direct network.", "") +
    $latency + @("", "Accepted ability uses cover the whole run. Other counts cover steady load.", "") +
    $activity + @("", "Average worker load and outbound traffic. Phase costs in ms/s are from the worst tick interval.", "") +
    $phases + @("", "## Source runs", "") + $sources
$outputRoot = Join-Path $PSScriptRoot "..\artifacts\load"
New-Item -ItemType Directory -Force -Path $outputRoot | Out-Null
$path = Join-Path $outputRoot ("playing-scale-" + (Get-Date -Format "yyyyMMdd-HHmmss") + ".md")
$lines | Set-Content -LiteralPath $path -Encoding UTF8
$lines | ForEach-Object { Write-Host $_ }
Write-Host "Report saved in $path"
exit $status
