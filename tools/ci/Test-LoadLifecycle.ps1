# Checks tools/LoadLifecycle.ps1, which decides when tools/Test-Load.ps1 stops a run early and what
# it cleans up, without Docker or services. The last case kills a real engine process.
#
# Exit codes: 0 every case holds, 1 a case failed.
$ErrorActionPreference = "Stop"
$library = Join-Path (Split-Path -Parent $PSScriptRoot) "LoadLifecycle.ps1"
. $library

$root = Join-Path ([IO.Path]::GetTempPath()) ("load-lifecycle-test-" + [Guid]::NewGuid().ToString("N"))
$shell = (Get-Process -Id $PID).Path
$failures = @()
$started = @()

function Assert-Equal([string]$Case, $Expected, $Actual) {
    if ("$Expected" -ne "$Actual") {
        $script:failures += "${Case}: expected '$Expected', got '$Actual'."
    }
}

function Get-Failure([scriptblock]$Action) {
    try { $null = & $Action; "" } catch { $_.Exception.Message }
}

function New-RunFolder([string]$Name) {
    (New-Item -ItemType Directory -Force (Join-Path $root $Name)).FullName
}

function Start-Shell([string]$File, [string[]]$ArgumentList) {
    $info = [Diagnostics.ProcessStartInfo]::new($shell, "-NoProfile -File `"$File`" $($ArgumentList -join ' ')")
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $process = [Diagnostics.Process]::Start($info)
    $script:started += $process
    $process
}

function Wait-File([string]$Path) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path -LiteralPath $Path)) {
        if ($watch.Elapsed.TotalSeconds -gt 30) { throw "'$Path' did not appear within 30 s." }
        Start-Sleep -Milliseconds 50
    }
}

try {
    $sleeper = Join-Path (New-RunFolder "scripts") "sleep.ps1"
    Set-Content -LiteralPath $sleeper -Value 'Start-Sleep -Seconds 90'
    $alive = Start-Shell $sleeper @()
    $ended = Start-Shell $sleeper @()
    $endedOwner = Open-LoadOwner $ended.Id
    $ended.Kill()
    $ended.WaitForExit()

    $folder = New-RunFolder "requested"
    Assert-Equal "no owner" "" (Get-Failure { Assert-LoadRequested $folder (Open-LoadOwner 0) })
    Assert-Equal "a running owner" "" (Get-Failure { Assert-LoadRequested $folder (Open-LoadOwner $alive.Id) })
    Assert-Equal "an ended owner" "The benchmark engine ended, so its run stops." (Get-Failure { Assert-LoadRequested $folder $endedOwner })
    Assert-Equal "an unknown owner" "The benchmark engine $([int]::MaxValue) is not running." (Get-Failure { Open-LoadOwner ([int]::MaxValue) })
    Set-Content -LiteralPath (Join-Path $folder "cancel") -Value ""
    Assert-Equal "a cancelled run" "Benchmark cancelled." (Get-Failure { Assert-LoadRequested $folder $null })

    $folder = New-RunFolder "services"
    $crash = Join-Path $folder "crash"
    Assert-Equal "running services" "" (Get-Failure { Assert-ServicesAlive $folder ([ordered]@{ Worker = $alive }) "during the run" })
    Assert-Equal "no crash marker" $false (Test-Path -LiteralPath $crash)
    $message = Get-Failure { Assert-ServicesAlive $folder ([ordered]@{ Worker = $alive; GameService = $ended }) "after the load" }
    Assert-Equal "an ended service" "GameService ended after the load. Its log is in '$folder'." $message
    $null = Get-Failure { Assert-ServicesAlive $folder ([ordered]@{ Worker = $null }) "during recovery" }
    Assert-Equal "the first cause stays" "GameService ended after the load" ([IO.File]::ReadAllText($crash))

    $folder = New-RunFolder "player"
    $failed = Join-Path $folder "player.failed"
    Save-PlayerFailure $folder $alive
    Assert-Equal "players that go on" $false (Test-Path -LiteralPath $failed)
    Set-Content -LiteralPath (Join-Path $folder "BenchB.failure") -Value "Turn timed out."
    Save-PlayerFailure $folder $ended
    Assert-Equal "a dead proxy fails the players" $false (Test-Path -LiteralPath $failed)
    Set-Content -LiteralPath (Join-Path $folder "generator.done") -Value "1"
    Save-PlayerFailure $folder $alive
    Assert-Equal "a dead generator fails the players" $false (Test-Path -LiteralPath $failed)
    Set-Content -LiteralPath (Join-Path $folder "steady.ended") -Value ""
    Save-PlayerFailure $folder $null
    Assert-Equal "a player that failed under load" "BenchB did not finish. Turn timed out." ([IO.File]::ReadAllText($failed))

    $script:ran = @()
    $result = Invoke-LoadCleanup @({ $script:ran += 1; "output" }, { throw "second" }, { $script:ran += 3 }, { throw "fourth" })
    Assert-Equal "every step runs" "1 3" $script:ran
    Assert-Equal "the failures" "second,fourth" ($result -join ",")
    Assert-Equal "no failures" 0 (Invoke-LoadCleanup @({ "output" })).Count

    $quick = Join-Path $root "scripts/quick.ps1"
    Set-Content -LiteralPath $quick -Value 'exit 3'
    Assert-Equal "the exit code of a command" 3 (Wait-Bounded (Start-Shell $quick @()) "It" 30)
    $hung = Start-Shell $sleeper @()
    Assert-Equal "a command that hangs" "It did not end within 1 s." (Get-Failure { Wait-Bounded $hung "It" 1 })
    Assert-Equal "a hung command is ended" $true $hung.HasExited

    # The run writes its progress to the engine's pipe, which closes when the engine is killed.
    $folder = New-RunFolder "killed"
    $run = Join-Path $root "scripts/run.ps1"
    Set-Content -LiteralPath $run -Value @'
param([string]$Library, [int]$Engine, [string]$Folder)
$ErrorActionPreference = "Stop"
. $Library
$owner = Open-LoadOwner $Engine
try {
    # The file appears with its id, never empty.
    [IO.File]::WriteAllText((Join-Path $Folder "starting"), "$PID")
    [IO.File]::Move((Join-Path $Folder "starting"), (Join-Path $Folder "running"))
    while ($true) {
        Write-Host "progress"
        Assert-LoadRequested $Folder $owner
        Start-Sleep -Milliseconds 50
    }
}
catch {
    Write-Host "stopped"
}
finally {
    $null = Invoke-LoadCleanup @(
        { Write-Host "cleaning"; [Console]::Out.Flush() },
        { [IO.File]::WriteAllText((Join-Path $Folder "cleaned"), "ok") }
    )
}
'@
    $engine = Join-Path $root "scripts/engine.ps1"
    Set-Content -LiteralPath $engine -Value @'
param([string]$Shell, [string]$Run, [string]$Library, [string]$Folder)
$info = [Diagnostics.ProcessStartInfo]::new($Shell, "-NoProfile -File `"$Run`" `"$Library`" $PID `"$Folder`"")
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
$child = [Diagnostics.Process]::Start($info)
$null = $child.StandardOutput.ReadToEndAsync()
Start-Sleep -Seconds 90
'@
    $owner = Start-Shell $engine @("`"$shell`"", "`"$run`"", "`"$library`"", "`"$folder`"")
    Wait-File (Join-Path $folder "running")
    Start-Sleep -Milliseconds 300
    # An empty id would be process 0. Killing that on Linux kills the whole process group, with the CI
    # runner in it.
    $childId = [int][IO.File]::ReadAllText((Join-Path $folder "running"))
    if ($childId -le 0) { throw "The run left no process id." }
    $child = [Diagnostics.Process]::GetProcessById($childId)
    $started += $child
    $owner.Kill()
    Assert-Equal "the run ends with its engine" "" (Get-Failure { Wait-File (Join-Path $folder "cleaned") })
    Assert-Equal "the run's process ends" $true ($child.WaitForExit(10000))
}
finally {
    foreach ($process in $started) {
        if (-not $process.HasExited) { $process.Kill(); $null = $process.WaitForExit(5000) }
    }
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Host "FAILED: $_" }
    exit 1
}
Write-Host "The load lifecycle helpers hold."
exit 0
