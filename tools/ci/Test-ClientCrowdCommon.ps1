# Checks the helpers of tools/ClientCrowdCommon.ps1 that decide what tools/Measure-ClientCrowd.ps1
# measures and reports, without Unity or a stack: the settings of the bots, the Mob variant of a
# size, the requests of the crowd test, the load samples that prove a recording undisturbed, and
# the summary tables, whose standing table must stay the baseline's table. Also checks how
# tools/LoadMonitor.ps1 waits for a quiet machine.
#
# Exit codes: 0 every case holds, 1 a case failed.
$ErrorActionPreference = "Stop"
. (Join-Path (Split-Path -Parent $PSScriptRoot) "LocalStackCommon.ps1")
. (Join-Path (Split-Path -Parent $PSScriptRoot) "ClientCrowdCommon.ps1")
. (Join-Path (Split-Path -Parent $PSScriptRoot) "LoadMonitor.ps1")

$root = Join-Path ([IO.Path]::GetTempPath()) ("client-crowd-common-test-" + [Guid]::NewGuid().ToString("N"))
$failures = @()

function Assert-Equal([string]$Case, $Expected, $Actual) {
    if ("$Expected" -ne "$Actual") {
        $script:failures += "${Case}: expected '$Expected', got '$Actual'."
    }
}

function Assert-True([string]$Case, [bool]$Condition) {
    if (-not $Condition) {
        $script:failures += "${Case}: does not hold."
    }
}

try {
    $null = New-Item -ItemType Directory -Force $root

    $route = [pscustomobject]@{
        replayVersion = 1
        packets = 20
        worldReloadSeconds = 2
        shownPlayers = @(12, 12, 12)
        shownMobs = @(4, 4, 4)
        effects = @(2, 2, 2)
        phases = @("standing", "inventory", "exploration", "town-entry", "fast-turns", "combat-approach", "combat-live", "combat-replay-1", "combat-replay-2") |
            ForEach-Object { [pscustomobject]@{ phase = $_; framesMs = @{ count = 10 } } }
    }
    Assert-CrowdRoute $route 12
    foreach ($field in @("shownPlayers", "shownMobs", "effects")) {
        $route.$field[1]--
        $refused = $false
        try { Assert-CrowdRoute $route 12 } catch { $refused = $true }
        Assert-True "Reject missing $field on replay" $refused
        $route.$field[1]++
    }
    $route.phases[-1].framesMs.count = 0
    $refused = $false
    try { Assert-CrowdRoute $route 12 } catch { $refused = $true }
    Assert-True "Reject missing second replay" $refused

    # Lists come as lists or, through powershell -File, as one text with commas.
    Assert-Equal "Sizes as a list" "100 200 400" ((ConvertTo-CrowdNumbers @("100", "200", "400") "-Bots" 1 900) -join " ")
    Assert-Equal "Sizes as one text" "100 200" ((ConvertTo-CrowdNumbers @("100,200") "-Bots" 1 900) -join " ")
    $refused = $null
    try { $null = ConvertTo-CrowdNumbers @("100,1000") "-Bots" 1 900 } catch { $refused = $_.Exception.Message }
    Assert-True "A size out of range" ("$refused" -match "'1000'")
    Assert-Equal "Every kind by default" "Standing Arrival Churn Mobs" ((ConvertTo-CrowdKinds @()) -join " ")
    Assert-Equal "Kinds in the order of a run" "Arrival Mobs" ((ConvertTo-CrowdKinds @("Mobs,Arrival")) -join " ")
    $refused = $null
    try { $null = ConvertTo-CrowdKinds @("Standing", "Crowd") } catch { $refused = $_.Exception.Message }
    Assert-True "An unknown kind" ("$refused" -match "'Crowd'")

    # A crowd that stays, and the churn of 200 slots between 120 and 200.
    $crowd = Get-CrowdBotSettings "Standing" 100
    Assert-Equal "Crowd bot minimum" 100 $crowd.MinimumActiveBots
    Assert-Equal "Crowd bot maximum" 100 $crowd.MaximumActiveBots
    Assert-Equal "Crowd bots stay" 86400 $crowd.MinimumOnlineSeconds
    $town = Get-CrowdBotSettings "Route" 100
    Assert-Equal "Route bots stay around the town" "100 86400 0.85 40" "$($town.MinimumActiveBots) $($town.MinimumOnlineSeconds) $($town.IdleChance) $($town.WanderRadiusMeters)"
    $churn = Get-CrowdBotSettings "Churn" 200
    Assert-Equal "Churn minimum" 120 $churn.MinimumActiveBots
    Assert-Equal "Churn slots" 200 $churn.MaximumActiveBots
    Assert-Equal "Churn target interval" 10 $churn.PopulationChangeIntervalSeconds
    Assert-Equal "Churn online time" "30-60" "$($churn.MinimumOnlineSeconds)-$($churn.MaximumOnlineSeconds)"
    Assert-Equal "Churn seed" 1337 $churn.Seed
    $arguments = @(ConvertTo-BotArguments $crowd)
    $botLog = Join-Path $root "bots.log"
    [IO.File]::WriteAllText($botLog, "Starting.`n")
    Assert-Equal "Bots before their first status" 0 (Get-BotStatus $botLog).Joined
    [IO.File]::AppendAllText($botLog, "Status: target 12, joined 3, joining 9, leaving 0; lifetime logins 3, clean logouts 0`nStatus: target 12, joined 11, joining 1, leaving 0; lifetime logins 13, clean logouts 2, session failures 1, ticket rejections 4; traffic`n")
    $status = Get-BotStatus $botLog
    Assert-Equal "The last status of the bots" "11 2 1" "$($status.Joined) $($status.CleanLogouts) $($status.SessionFailures)"
    Assert-Equal "Bot arguments" "--ActiveSimulationBots:MinimumActiveBots 100 --ActiveSimulationBots:MaximumActiveBots 100" (($arguments | Select-Object -First 4) -join " ")

    # The Mobs of a size are shared between the variant's areas.
    Assert-Equal "Mobs that divide" "25 25 25 25" ((Split-MobCount 100 4) -join " ")
    Assert-Equal "Mobs that do not divide" "2 2 2 1" ((Split-MobCount 7 4) -join " ")
    Assert-Equal "Fewer Mobs than areas" "1 1 0 0" ((Split-MobCount 2 4) -join " ")
    $template = [IO.File]::ReadAllText((Join-Path (Split-Path -Parent $PSScriptRoot) "load/client-crowd-mobs.json"))
    Assert-Equal "Mob actor" "mob.grey_wolf" (Get-MobVariantActor $template)
    $variant = New-MobVariantScenario $template 100 | ConvertFrom-Json
    Assert-Equal "A variant of 100 Mobs" "25 25 25 25" ((@($variant.worldVariant.areas) | ForEach-Object { $_.count }) -join " ")
    Assert-True "A variant keeps the patrols" (@($variant.worldVariant.areas | Where-Object { @($_.patrol).Count -lt 2 }).Count -eq 0)
    $small = New-MobVariantScenario $template 2 | ConvertFrom-Json
    Assert-Equal "A variant leaves out an area without Mobs" "1 1" ((@($small.worldVariant.areas) | ForEach-Object { $_.count }) -join " ")

    # A request counts until the script answers it.
    $requests = Join-Path $root "requests"
    $null = New-Item -ItemType Directory -Force $requests
    [IO.File]::WriteAllText((Join-Path $requests "crowd-player-100-1-depart.request"), "x")
    [IO.File]::WriteAllText((Join-Path $requests "crowd-player-100-1-return.request"), "x")
    [IO.File]::WriteAllText((Join-Path $requests "crowd-player-100-1-return.done"), "x")
    $pending = @(Get-PendingCrowdRequests $requests)
    Assert-Equal "Pending requests" "depart" (($pending | ForEach-Object { $_.Request }) -join " ")
    Complete-CrowdRequest $pending[0]
    Assert-Equal "An answered request" 0 @(Get-PendingCrowdRequests $requests).Count
    Assert-Equal "No results folder yet" 0 @(Get-PendingCrowdRequests (Join-Path $root "missing")).Count

    $samples = @(100, 0, 100, 0, 100 | ForEach-Object { [pscustomobject]@{ knownBots = $_ } })
    Assert-CrowdMemoryCycles $samples 100 2
    $refused = $null
    try { Assert-CrowdMemoryCycles $samples 100 3 } catch { $refused = $_.Exception.Message }
    Assert-True "A missing return" ("$refused" -match "Incomplete")
    $samples[3].knownBots = 1
    $refused = $null
    try { Assert-CrowdMemoryCycles $samples 100 2 } catch { $refused = $_.Exception.Message }
    Assert-True "A bot that stayed" ("$refused" -match "sample 3")

    # Load samples every 2 s from 10:00:00 on, one without the graphics card's use.
    $invariant = [Globalization.CultureInfo]::InvariantCulture
    $start = [DateTime]::new(2026, 11, 16, 10, 0, 0, [DateTimeKind]::Utc)
    $csv = @("utc,foreignProcessors,foreignGpuPercent,processorPercent,playerPrivateMegabytes,playerWorkingSetMegabytes,foreign")
    for ($second = 0; $second -le 20; $second += 2) {
        $busy = if ($second -eq 12) { "3.50" } else { "0.50" }
        $gpu = if ($second -eq 14) { "" } else { "1.0" }
        $csv += [string]::Format($invariant, "{0:o},{1},{2},60,{3},{4},chrome", $start.AddSeconds($second), $busy, $gpu, 1000 + $second, 1200 + $second)
    }

    $loadPath = Join-Path $root "load.csv"
    [IO.File]::WriteAllLines($loadPath, [string[]]$csv)
    $quiet = Measure-Load $loadPath $start.AddSeconds(1) $start.AddSeconds(9)
    Assert-Equal "Samples of a recording" 5 $quiet.Samples
    Assert-True "Samples cover a quiet recording" (Test-LoadCovered $quiet 10)
    Assert-Equal "A covered recording has no gap" 0 $quiet.LargestGapSeconds
    $first = Measure-Load $loadPath $start.AddSeconds(-1) $start.AddSeconds(1)
    Assert-Equal "The first row's own interval is unknown" "1 1" "$($first.Samples) $($first.UncoveredSeconds)"
    $hole = Measure-Load $loadPath $start.AddSeconds(11) $start.AddSeconds(17)
    Assert-Equal "A row that measured nothing leaves its interval uncovered" "3 2 2 6" "$($hole.Samples) $($hole.LargestGapSeconds) $($hole.UncoveredSeconds) $($hole.Seconds)"
    $afterHole = Measure-Load $loadPath $start.AddSeconds(12.5) $start.AddSeconds(13.5) 10
    Assert-Equal "A later sample does not stand in for the one that measured nothing" 0 $afterHole.Samples
    $halfCovered = Measure-Load $loadPath $start.AddSeconds(11) $start.AddSeconds(14)
    Assert-True "A recording that is mostly uncovered proves nothing" ("$(Get-LoadProblem @([pscustomobject]@{ Name = 'arrival'; Load = $halfCovered }) 10 2.5 10)" -match "do not cover the arrival")
    Assert-Equal "Foreign processors of a recording" "0.50" (Format-Number $quiet.ForeignProcessors "0.00")
    Assert-Equal "Largest private memory of a recording" 1010 $quiet.PlayerPrivateMegabytes
    $short = Measure-Load $loadPath $start.AddSeconds(16.5) $start.AddSeconds(17.0) 0
    Assert-Equal "A short recording between samples" 0 $short.Samples
    $covered = Measure-Load $loadPath $start.AddSeconds(16.5) $start.AddSeconds(17.0) 10
    Assert-Equal "A short recording takes only the first sample after it" 1 $covered.Samples
    $disturbed = Measure-Load $loadPath $start.AddSeconds(10.5) $start.AddSeconds(11.5) 10
    Assert-Equal "Later idle samples do not dilute a disturbed short recording" "3.50" (Format-Number $disturbed.ForeignProcessors "0.00")
    $before = Measure-Load $loadPath $start.AddSeconds(8.5) $start.AddSeconds(9.5) 10
    Assert-Equal "A disturbance after a short recording is not its own" "0.50" (Format-Number $before.ForeignProcessors "0.00")
    $atStart = Measure-Load $loadPath $start.AddSeconds(12) $start.AddSeconds(13) 0
    Assert-Equal "A sample at the start measured the time before it" 0 $atStart.Samples
    $withoutGpu = Measure-Load $loadPath $start.AddSeconds(13) $start.AddSeconds(15) 0
    Assert-Equal "A sample without the graphics card's use is none" 0 $withoutGpu.Samples
    $busyLoad = Measure-Load $loadPath $start.AddSeconds(11) $start.AddSeconds(13) 0
    Assert-Equal "No problem in a quiet recording" "" "$(Get-LoadProblem @([pscustomobject]@{ Name = 'arrival'; Load = $quiet }) 10 2.5 10)"
    Assert-True "A recording without samples proves nothing" ("$(Get-LoadProblem @([pscustomobject]@{ Name = 'arrival'; Load = $short }) 10 2.5 10)" -match "do not cover the arrival")
    Assert-True "A busy recording is disturbed" ("$(Get-LoadProblem @([pscustomobject]@{ Name = 'arrival'; Load = $quiet }, [pscustomobject]@{ Name = 'return'; Load = $busyLoad }) 10 2.5 10)" -match "disturbed the return")
    Assert-True "No samples cover nothing" (-not (Test-LoadCovered $short 10))
    Save-BackgroundLoad $root $start.AddSeconds(1) $start.AddSeconds(9)
    $background = Get-Content -LiteralPath (Join-Path $root "background.json") -Raw | ConvertFrom-Json
    Assert-Equal "The saved load of a run" "0.50 1.0 1010 chrome" ("{0} {1} {2} {3}" -f (Format-Number $background.processors "0.00"), (Format-Number $background.graphicsPercent "0.0"), $background.playerMiB, $background.top)
    Remove-Item -LiteralPath (Join-Path $root "background.json")
    Save-BackgroundLoad $root $start.AddSeconds(30) $start.AddSeconds(40)
    Assert-True "Uncovered time saves no load" (-not (Test-Path -LiteralPath (Join-Path $root "background.json")))
    Assert-Equal "Private memory near a moment" 1006 (Get-PrivateMemoryNear $loadPath $start.AddSeconds(6.4))
    Assert-Equal "Ignore a closer sample during shutdown" 1006 (Get-PrivateMemoryNear $loadPath $start.AddSeconds(7.9))
    Assert-Equal "No sample before the first reading" "" "$(Get-PrivateMemoryNear $loadPath $start.AddSeconds(-1))"
    Assert-Equal "No private memory far from every sample" "" "$(Get-PrivateMemoryNear $loadPath $start.AddSeconds(40))"

    # The wait for a quiet machine, with scripted samples of 0.1 s of processor time or 9 s.
    & {
        function Write-Step([string]$Message) { }
        function Start-Sleep { }
        function Get-ForeignLoadSample {
            $script:taken++
            $kind = if ($script:taken -le $script:script.Count) { $script:script[$script:taken - 1] } else { "quiet" }
            if ($kind -eq "error") { throw "No answer." }
            [pscustomobject]@{
                Seconds = $(if ($kind -eq "busy") { 9 } else { 0.1 }); Names = @("build")
                GpuPercent = $(if ($kind -eq "gpu") { 50 } elseif ($kind -ne "unknown") { 0 }); GpuNames = @()
            }
        }
        # The first sample only starts the count.
        foreach ($case in @(@("a quiet machine", 4, @()), @("a busy program", 18, @("quiet", "quiet", "busy")),
                @("a busy graphics card", 18, @("quiet", "quiet", "gpu")), @("an unknown graphics card", 18, @("quiet", "quiet", "unknown")),
                @("a sample that fails", 18, @("quiet", "quiet", "error")), @("a first sample that fails", 17, @("error")))) {
            $script:taken = 0
            $script:script = $case[2]
            Wait-QuietMachine $root 1 1 5 1 3
            Assert-Equal "Samples of the wait for $($case[0])" $case[1] $script:taken
        }
        $script:taken = 0
        $script:script = @("busy") * 1000
        $refused = $null
        try { Wait-QuietMachine $root 1 1 5 0 3 } catch { $refused = $_.Exception.Message }
        Assert-True "The wait ends on a machine that stays busy" ("$refused" -match "kept the processor")
    }

    # Which processes are the measurement's own: 1 the engine, 2 its service, 3 the open Editor
    # of the project, 4 another program that got the number of the service's ended parent, 5 and
    # 6 Docker with its network bridge, 7 a wsl.exe of the user.
    & {
        $begin = [DateTime]::new(2026, 1, 1)
        function Get-CimInstance([string]$Class, [string[]]$Property, [string]$Filter) {
            $process = { param($id, $parent, $name, $minute) [pscustomobject]@{
                    ProcessId = $id; ParentProcessId = $parent; Name = $name; CreationDate = $begin.AddMinutes($minute)
                    ExecutablePath = ""; CommandLine = "$name -projectPath $root" } }
            $editor = & $process 3 0 "Unity.exe" 0
            if ($Filter) { $editor } else { (& $process 1 0 "engine.exe" 1), (& $process 2 1 "service.exe" 2), $editor, (& $process 4 2 "other.exe" 0),
                (& $process 5 0 "com.docker.backend.exe" 0), (& $process 6 5 "wsl.exe" 1), (& $process 7 0 "wsl.exe" 1) }
        }
        $own = { param($editor) (Get-MeasurementProcessIds $root 1 $editor).Keys | Sort-Object }
        Assert-Equal "An open Editor is another program for the benchmark" "1 2 5 6" "$(& $own $false)"
        Assert-Equal "An open Editor that starts the player belongs to the measurement" "1 2 3 5 6" "$(& $own $true)"
    }

    # The end of the monitor, with and without the times of the load.
    & {
        $script:said = @()
        function Write-Step([string]$Message) { $script:said += $Message }
        function Start-Sleep { }
        function Stop-LoadMonitor($Job) { "The load monitor had stopped (Failed)." }
        $saved = Join-Path $root "background.json"
        $job = [pscustomobject]@{ PSBeginTime = $start.AddSeconds(1).ToLocalTime() }
        Complete-LoadMonitor $job $root $null $start.AddSeconds(9)
        Assert-Equal "Without a start the load counts since the monitor began" 0.5 (Get-Content -LiteralPath $saved -Raw | ConvertFrom-Json).processors
        Assert-Equal "A monitor that stopped by itself is reported" "WARNING: The load monitor had stopped (Failed)." "$script:said"
        Remove-Item -LiteralPath $saved
        Complete-LoadMonitor $job $root $start.AddSeconds(30) $null
        Assert-True "Unknown load leaves no file" (-not (Test-Path -LiteralPath $saved))
    }

    # The summary of a crowd of 100 with its return, a churn, and Mobs.
    $statistics = '{ "count": 600, "average": 5.0, "p50": 4.5, "p95": 7.2, "p99": 9.6, "maximum": 14.6 }'
    $summary = '{ "durationSeconds": 60.0, "frameMilliseconds": ' + $statistics + ', "slowFrames": 12, "hitchFrames": 0, "remoteStarvedPercent": 0.0, "remoteStarvations": 0, "longestRemoteStarvationSeconds": 0.0 }'
    $machine = '"runtime": "IL2CPP", "platform": "player", "screenWidth": 1920, "screenHeight": 1080, "graphicsDevice": "GPU", "processor": "CPU"'
    $stretch = '{ "measured": true, "shownSeconds": 1.7, "summary": ' + $summary + ' }'
    $memory = '[ { "moment": "with the crowd", "knownBots": 100, "allocatedMegabytes": 312.2, "reservedMegabytes": 809.0, "managedHeapMegabytes": 14.0, "bodyMeshes": 37, "bodyMaterials": 210, "bodyGarments": 12, "bodyAttachments": 3 },' +
        ' { "moment": "crowd gone", "knownBots": 0, "allocatedMegabytes": 300.0, "reservedMegabytes": 809.0, "managedHeapMegabytes": 12.0, "bodyMeshes": 37, "bodyMaterials": 210, "bodyGarments": 2, "bodyAttachments": 0 },' +
        ' { "moment": "crowd back", "knownBots": 100, "allocatedMegabytes": 313.0, "reservedMegabytes": 809.0, "managedHeapMegabytes": 14.0, "bodyMeshes": 37, "bodyMaterials": 210 } ]'
    $crowdResult = ('{ ' + $machine + ', "mode": "crowd", "standing": true, "crowdShownSeconds": 1.7, "activationFrameMilliseconds": 214.37, "entryMilliseconds": 380.12, "ownerSnapshotsPerSecond": 15.0, "allocatedMegabytes": 312.2, "reservedMegabytes": 809.0, "managedHeapMegabytes": 14.0, "summary": ' + $summary +
        ', "arrival": ' + $stretch + ', "returnArrival": ' + $stretch + ', "memory": ' + $memory + ' }') | ConvertFrom-Json
    $churnResult = ('{ ' + $machine + ', "mode": "churn", "standing": true, "summary": ' + $summary + ', "arrival": { "measured": false }, "returnArrival": { "measured": false }, "memory": [], "fewestKnownBots": 160, "mostKnownBots": 200, "spawnsPerSecond": 3.04, "despawnsPerSecond": 2.96 }') | ConvertFrom-Json
    $mobResult = ('{ ' + $machine + ', "mode": "mobs", "standing": true, "crowdShownSeconds": 2.1, "activationFrameMilliseconds": 98.04, "allocatedMegabytes": 290.0, "reservedMegabytes": 700.0, "managedHeapMegabytes": 11.0, "summary": ' + $summary + ', "arrival": ' + $stretch + ', "returnArrival": { "measured": false }, "memory": [] }') | ConvertFrom-Json
    $load = [pscustomobject]@{ PlayerPrivateMegabytes = 1842.0; ProcessorPercent = 64.2 }
    $entries = @(
        [pscustomobject]@{ Kind = "crowd"; Count = 100; Result = $crowdResult; Loads = @{ Arrival = $load; Standing = $load; Return = $load }; PrivateMemory = @(1842.0, 1700.0, $null) },
        [pscustomobject]@{ Kind = "churn"; Count = 200; Result = $churnResult; Loads = @{ Standing = $load }; PrivateMemory = @() },
        [pscustomobject]@{ Kind = "mobs"; Count = 100; Result = $mobResult; Loads = @{ Arrival = $load; Standing = $load }; PrivateMemory = @() })
    $lines = @(New-CrowdSummary $entries)
    $expected = @(
        "Crowd baseline, IL2CPP player, 1920 by 1080, GPU, CPU",
        "| Bots | Shown after | Frame p50 / p95 / p99 / max | Owner snapshots per s | Remote starved | Allocated / reserved / managed | Player private memory | Machine busy |",
        "| ---: | ---: | --- | ---: | --- | --- | ---: | ---: |",
        "| 100 | 1.7 s | 4.5 / 7.2 / 9.6 / 14.6 ms | 15.0 | 0.00 %, 0 times, longest 0.00 s | 312 / 809 / 14 MB | 1842 MB | 64 % |")
    for ($index = 0; $index -lt $expected.Count; $index++) {
        Assert-Equal "Standing table line $($index + 1)" $expected[$index] $lines[$index]
    }

    Assert-True "Arrival header with the entry" ($lines -contains "| Bots | Arrival | World entry / activation frame | Shown after | Longest frame | Frames over 33.3 ms | Frames over 16.7 ms | Frame p50 / p95 / p99 | Machine busy |")
    Assert-True "Arrival of the first crowd, after the entry into the World" ($lines -contains "| 100 | first | 380.1 / 214.4 ms | 1.7 s | 14.6 ms | 0 | 12 | 4.5 / 7.2 / 9.6 ms | 64 % |")
    Assert-True "Arrival of the crowd that came back, without an activation" ($lines -contains "| 100 | return | - | 1.7 s | 14.6 ms | 0 | 12 | 4.5 / 7.2 / 9.6 ms | 64 % |")
    Assert-True "Memory header with the content entries" ($lines -contains "| Bots | Moment | Bots known | Allocated / reserved / managed | Player private memory | Body meshes / materials | Body garments / attachments |")
    Assert-True "Memory once the crowd left" ($lines -contains "| 100 | crowd gone | 0 | 300 / 809 / 12 MB | 1700 MB | 37 / 210 | 2 / 0 |")
    # The last row stands for a result from before the content entries were counted.
    Assert-True "Memory without a sample or content entries" ($lines -contains "| 100 | crowd back | 100 | 313 / 809 / 14 MB | - MB | 37 / 210 | - |")
    Assert-True "Churn" ($lines -contains "| 200 | 160 to 200 | 3.0 | 3.0 | 4.5 / 7.2 / 9.6 ms | 14.6 ms | 0 | 0.00 %, 0 times, longest 0.00 s | 64 % |")
    Assert-True "Mobs header with the entry" ($lines -contains "| Mobs | World entry / activation frame | Shown after | Arrival longest frame / over 33.3 ms | Frame p50 / p95 / p99 / max | Frames over 33.3 ms | Remote starved | Allocated / reserved / managed | Player private memory | Machine busy |")
    # The Mob result stands for one from before the entry was measured.
    Assert-True "Mobs" ($lines -contains "| 100 | - / 98.0 ms | 2.1 s | 14.6 ms / 0 | 4.5 / 7.2 / 9.6 / 14.6 ms | 0 | 0.00 %, 0 times, longest 0.00 s | 290 / 700 / 11 MB | 1842 MB | 64 % |")
    # A result from before the activation frame was measured shows none.
    $olderMobs = ($mobResult | ConvertTo-Json -Depth 10 | ConvertFrom-Json)
    $olderMobs.PSObject.Properties.Remove("activationFrameMilliseconds")
    $olderLines = @(New-CrowdSummary @([pscustomobject]@{ Kind = "mobs"; Count = 100; Result = $olderMobs; Loads = @{ Arrival = $load; Standing = $load }; PrivateMemory = @() }))
    Assert-True "Mobs without an activation frame" ($olderLines -contains "| 100 | - | 2.1 s | 14.6 ms / 0 | 4.5 / 7.2 / 9.6 / 14.6 ms | 0 | 0.00 %, 0 times, longest 0.00 s | 290 / 700 / 11 MB | 1842 MB | 64 % |")
    Assert-Equal "Tables" 5 @($lines | Where-Object { $_ -like "| ---*" }).Count

    # A run of one kind prints only its tables.
    $churnOnly = @(New-CrowdSummary @($entries[1]))
    Assert-True "A churn alone" ($churnOnly[0] -like "Crowd churn, *" -and @($churnOnly | Where-Object { $_ -like "| ---*" }).Count -eq 1)
    $standingOnly = @(New-CrowdSummary $entries @("Standing"))
    Assert-Equal "Only the standing table" 1 @($standingOnly | Where-Object { $_ -like "| ---*" }).Count
    $standalone = $crowdResult | Select-Object * -ExcludeProperty arrival,returnArrival
    $cycle = @(New-CrowdSummary @([pscustomobject]@{
            Kind = "crowd"; Count = 100; Result = $standalone; Loads = @{ Standing = $load }; PrivateMemory = @(1842.0, 1700.0, $null)
        }) @("Standing"))
    Assert-Equal "Standalone standing and departure tables" 2 @($cycle | Where-Object { $_ -like "| ---*" }).Count
    $arrivalOnly = @(New-CrowdSummary $entries @("Arrival"))
    Assert-True "Only the arrival and memory tables" ($arrivalOnly[0] -like "Crowd arrival, *" -and @($arrivalOnly | Where-Object { $_ -like "| ---*" }).Count -eq 2)
}
finally {
    if (Test-Path -LiteralPath $root) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}

if ($failures.Count -gt 0) {
    foreach ($failure in $failures) {
        Write-Host "  $failure"
    }

    Write-Host "Result: the client crowd helpers failed $($failures.Count) case(s)"
    exit 1
}

Write-Host "Result: the client crowd helpers hold in every case"
exit 0
