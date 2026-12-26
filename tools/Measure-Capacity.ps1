# Measures every part of the servers alone, in several sizes. docs/CAPACITY.md describes the steps.
param(
    [string[]]$Parts = @("worker", "group", "directory", "social", "proxy"),
    # Only the steps whose id is like one of these, such as group-*.
    [string[]]$Steps = @("*"),
    # An earlier measurement to go on with. Steps that have a result are left out.
    [string]$Folder,
    # Prints the steps and runs nothing.
    [switch]$Plan,
    # What other programs may use before a step starts.
    [double]$QuietProcessors = 1.5,
    [ValidateRange(1, 1440)][int]$QuietTimeoutMinutes = 240,
    # How often a step is tried in all when CapacityRules in tools/Benchmark says that it is worth nothing.
    [ValidateRange(1, 10)][int]$Attempts = 4
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$StackStepPrefix = "capacity"
. (Join-Path $PSScriptRoot "LocalStackCommon.ps1")
. (Join-Path $PSScriptRoot "LoadMonitor.ps1")

# "powershell -File" gives a list as one text.
$Parts = @($Parts -split "," | ForEach-Object Trim)
$Steps = @($Steps -split "," | ForEach-Object Trim)
$known = "worker", "group", "directory", "social", "proxy"
$unknown = @($Parts | Where-Object { $known -notcontains $_ })
if ($unknown.Count -gt 0) { throw "Unknown part: $($unknown -join ', '). The parts are $($known -join ', ')." }

function New-Step([string]$Part, [string]$Id, [string]$Kind, [hashtable]$Arguments) {
    [pscustomobject]@{ Part = $Part; Id = $Id; Kind = $Kind; Arguments = $Arguments }
}

$all = @(
    foreach ($players in 250, 500, 1000, 1250, 1500) { New-Step worker "worker-$players" load @{ Scenario = "playing-$players" } }
    New-Step worker "worker-1000-again" load @{ Scenario = "playing-1000" }
    foreach ($players in 500, 1000, 2000, 5000, 10000) { New-Step group "group-$players" load @{ Scenario = "capacity-group-$players" } }
    New-Step group "group-10000-again" load @{ Scenario = "capacity-group-10000" }
    New-Step group "group-history" load @{ Scenario = "capacity-group-history" }
    New-Step group "group-20000" load @{ Scenario = "capacity-group-20000" }
    New-Step directory "directory" directory @{ Players = 100000; Seconds = 60 }
    New-Step directory "directory-again" directory @{ Players = 100000; Seconds = 60 }
    New-Step directory "directory-history" directory @{ Players = 100000; Seconds = 60; HistoryRows = 3000000; Phases = @("visits"); Multiples = @(1, 2) }
    New-Step directory "directory-100-groups" directory @{ Players = 100000; Seconds = 60; Groups = 100; Phases = @("visits"); Multiples = @(1, 5, 10) }
    foreach ($players in 10000, 30000, 60000, 80000, 100000) { New-Step social "social-$players" social @{ Players = $players; Seconds = 60; Instances = 2; Processors = 4; Phases = @("normal") } }
    New-Step social "social-30000-one" social @{ Players = 30000; Seconds = 60; Instances = 1; Processors = 4; Phases = @("normal") }
    New-Step social "social-30000-again" social @{ Players = 30000; Seconds = 60; Instances = 2; Processors = 4; Phases = @("normal") }
    foreach ($players in 5000, 10000) { New-Step proxy "proxy-social-$players" social @{ Players = $players; Seconds = 60; Instances = 2; Processors = 4; Phases = @("normal"); Proxy = $true } }
    New-Step proxy "proxy-requests" directory @{ Players = 10000; Seconds = 60; Proxy = $true }
) | Where-Object { $step = $_; $Parts -contains $step.Part -and @($Steps | Where-Object { $step.Id -like $_ }).Count -gt 0 }

if (@($all).Count -eq 0) { throw "No step is like $($Steps -join ', '). -Plan lists them." }
if ($Plan) {
    $all | ForEach-Object {
        $step = $_
        [pscustomobject]@{ Part = $step.Part; Step = $step.Id; Run = (($step.Arguments.GetEnumerator() | Sort-Object Key | ForEach-Object { "-$($_.Key) $($_.Value -join ',')" }) -join " ") }
    } | Format-Table -AutoSize -Wrap
    exit 0
}

# The results are filed under the commit, so it must hold the servers that run. Every step builds them again.
$commit = git -C $root rev-parse HEAD
function Assert-SameServers {
    if (git -C $root status --porcelain -- src content) { throw "Commit the changes below src and content first." }
    git -C $root diff --quiet $commit HEAD -- src content
    if ($LASTEXITCODE -ne 0) { throw "The servers changed since this measurement began. Start it again with -Folder." }
}
Assert-SameServers
if (-not $Folder) { $Folder = Join-Path $root ("artifacts\capacity\" + (Get-Date -Format "yyyyMMdd-HHmmss")) }
New-Item -ItemType Directory -Force $Folder | Out-Null
$Folder = (Resolve-Path -LiteralPath $Folder).Path
dotnet build (Join-Path $root "tools\Benchmark") --configuration Release --verbosity quiet --nologo
if ($LASTEXITCODE -ne 0) { throw "The benchmark tool did not build." }
$tool = Join-Path $root "tools\Benchmark\bin\Release\net10.0\Mmorpg.Tools.Benchmark.exe"
$client = Join-Path $root "src\Client"

# Starts the script of a step and gives the file or folder with its result, or nothing.
function Invoke-Step($Step, [string]$Log) {
    $arguments = $Step.Arguments
    if ($Step.Kind -eq "load") {
        $result = $null
        & (Join-Path $PSScriptRoot "Test-Load.ps1") @arguments -SplitProcessors -RunDirectory ([ref]$result) *> $Log
        $script:exitCode = $LASTEXITCODE
        if ($result -and (Test-Path (Join-Path $result "generator-report.json"))) { return $result }
        return
    }

    $script, $name = if ($Step.Kind -eq "directory") { "Measure-Directory.ps1", "directory.json" } else { "Measure-SocialInstances.ps1", "instances-*.json" }
    $before = Get-Date
    & (Join-Path $PSScriptRoot $script) @arguments *> $Log
    $script:exitCode = $LASTEXITCODE
    Get-ChildItem (Join-Path $root "artifacts\$($Step.Kind)") -Recurse -Filter $name -ErrorAction SilentlyContinue |
        Where-Object { $_.LastWriteTime -ge $before } | Select-Object -Last 1 -ExpandProperty FullName
}

# Programs of other projects can start in the middle of a step, for example.
function Test-Step([string]$Place) {
    Push-Location $root
    try { & $tool capacity check $Place | ForEach-Object { Write-Step $_ } }
    finally { Pop-Location }
    $LASTEXITCODE -eq 0
}

$failed = @()
$tries = @{}
$queue = [Collections.Generic.Queue[object]]::new()
$all | ForEach-Object { $queue.Enqueue($_) }
while ($queue.Count -gt 0) {
    $step = $queue.Dequeue()
    $place = Join-Path $Folder $step.Id
    $known = Join-Path $place "run.json"
    if (-not $tries[$step.Id] -and (Test-Path $known) -and (Test-Step $place)) {
        Write-Step "$($step.Id) has a result."
        continue
    }

    New-Item -ItemType Directory -Force $place | Out-Null
    Get-ChildItem -LiteralPath $place -File | Remove-Item
    Wait-QuietMachine $client $PID $QuietProcessors 100 $QuietTimeoutMinutes 5
    Assert-SameServers
    Write-Step "$($step.Id) starts."
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $monitor = Start-LoadMonitor (Join-Path $place "load.csv") $client
    $watch = Start-Process $tool -ArgumentList "capacity", "watch", "`"$place`"", $PID -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $place "watch.log") -RedirectStandardError (Join-Path $place "watch-errors.log")
    # Reading ExitCode later needs the handle.
    $null = $watch.Handle
    $result = $null
    $script:exitCode = -1
    $quietFrom = $quietTo = [DateTime]::UtcNow
    try {
        # The first sample of both takes some seconds. The time after it shows what the idle computer uses.
        Start-Sleep -Seconds 10
        $quietFrom = [DateTime]::UtcNow
        Start-Sleep -Seconds 15
        $quietTo = [DateTime]::UtcNow
        $result = Invoke-Step $step (Join-Path $place "run.log")
    }
    catch {
        Write-Step "$($step.Id) stopped: $($_.Exception.Message)"
    }
    finally {
        # The last phase ends between two samples.
        Start-Sleep -Seconds 6
        New-Item -ItemType File -Force (Join-Path $place "usage.jsonl.stop") | Out-Null
        $stopped = $watch.WaitForExit(20000)
        if (-not $stopped) { $watch.Kill() }
        $problem = Stop-LoadMonitor $monitor
    }

    if (-not $stopped -or $watch.ExitCode -ne 0) { $problem = "The usage was not recorded; see watch-errors.log." }
    if ($problem) { $result = "" }
    $part, $players = switch ($step.Kind) {
        "load" {
            $scenario = Get-Content -Raw (Join-Path $root "tools\load\scenarios\$($step.Arguments.Scenario).json") | ConvertFrom-Json
            if ($scenario.historySeconds) { "group-with-deletes" } else { $step.Part }
            if ($scenario.shards) { $scenario.shards * $scenario.playersPerShard }
            elseif ($scenario.scaleFrom) { $scenario.bots }
            else { $scenario.generator.bots }
        }
        "directory" {
            if ($step.Arguments.Proxy) { "proxy-requests" } elseif ($step.Arguments.HistoryRows) { "directory-with-history" } else { "directory-visits" }
            $step.Arguments.Players
        }
        default { if ($step.Arguments.Proxy) { "proxy-social" } else { "social" }; $step.Arguments.Players }
    }
    [ordered]@{
        kind = $step.Kind; result = "$result"; quietFrom = $quietFrom.ToString("o"); quietTo = $quietTo.ToString("o"); exitCode = $script:exitCode
        part = $part; players = $players; commit = $commit
    } | ConvertTo-Json | ForEach-Object { [IO.File]::WriteAllText($known, $_) }
    Write-Step ("{0} took {1:N0} s. {2}" -f $step.Id, $clock.Elapsed.TotalSeconds, $problem)
    if (Test-Step $place) { continue }
    $tries[$step.Id] = 1 + $tries[$step.Id]
    if ($tries[$step.Id] -lt $Attempts) {
        Write-Step "$($step.Id) runs again last."
        $queue.Enqueue($step)
    }
    else { $failed += $step.Id }
}

Write-Step "Results: $Folder"
if ($failed.Count -gt 0) {
    Write-Step "Without a result: $($failed -join ', '). Run again with -Folder to repeat them."
    exit 1
}
exit 0
