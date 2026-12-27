# The rules that decide when tools/Test-Load.ps1 stops a run early and what it leaves behind.
# Dot-source it after LocalStackCommon.ps1. tools/ci/Test-LoadLifecycle.ps1 checks it without Docker.

# The benchmark engine that started the run, or null. The open handle keeps a reused process id
# from passing for the engine.
function Open-LoadOwner([int]$ProcessId) {
    if ($ProcessId -le 0) {
        return $null
    }
    try {
        $owner = [Diagnostics.Process]::GetProcessById($ProcessId)
        $null = $owner.Handle
        $owner
    }
    catch {
        throw "The benchmark engine $ProcessId is not running."
    }
}

function Assert-LoadRequested([string]$RunFolder, $Owner) {
    if ($null -ne $Owner -and $Owner.HasExited) {
        throw "The benchmark engine ended, so its run stops."
    }
    if (Test-Path -LiteralPath (Join-Path $RunFolder "cancel")) {
        throw "Benchmark cancelled."
    }
}

# Fails when a service that should still run has ended. The marker makes the engine report a crash.
function Assert-ServicesAlive([string]$RunFolder, [Collections.IDictionary]$Services, [string]$When) {
    foreach ($name in $Services.Keys) {
        if ($null -eq $Services[$name] -or $Services[$name].HasExited) {
            Save-LoadCrash $RunFolder "$name ended $When"
            throw "$name ended $When. Its log is in '$RunFolder'."
        }
    }
}

# The first cause wins. A later failure is usually its consequence.
function Save-LoadCrash([string]$RunFolder, [string]$Cause) {
    $path = Join-Path $RunFolder "crash"
    if (-not (Test-Path -LiteralPath $path)) {
        [IO.File]::WriteAllText($path, $Cause)
    }
}

# Keeps why a benchmark player failed, when the load generator and the network proxy still worked.
# Call it before anything stops, because the cleanup itself ends the players' connections.
function Save-PlayerFailure([string]$RunFolder, $Proxy) {
    $generatorStopped = (Test-Path -LiteralPath (Join-Path $RunFolder "generator.failed")) -or
        ((Test-Path -LiteralPath (Join-Path $RunFolder "generator.done")) -and -not (Test-Path -LiteralPath (Join-Path $RunFolder "steady.ended")))
    if ($generatorStopped -or ($null -ne $Proxy -and $Proxy.HasExited)) {
        return
    }
    foreach ($role in "BenchA", "BenchB") {
        $failure = Join-Path $RunFolder "$role.failure"
        if (Test-Path -LiteralPath $failure) {
            [IO.File]::WriteAllText((Join-Path $RunFolder "player.failed"), "$role did not finish. $([IO.File]::ReadAllText($failure).Trim())")
            return
        }
    }
}

# The exit code of a process, which is ended with its children when it takes too long. A hung Docker
# answers nothing and fails nothing, so a run without a limit would wait for it for ever.
function Wait-Bounded([Diagnostics.Process]$Process, [string]$What, [int]$Seconds) {
    # The open handle keeps the exit code.
    $null = $Process.Handle
    if ($Process.WaitForExit($Seconds * 1000)) {
        return $Process.ExitCode
    }
    if ($env:OS -eq "Windows_NT") {
        & taskkill.exe /PID $Process.Id /T /F | Out-Null
    }
    else {
        $Process.Kill()
    }
    $null = $Process.WaitForExit(5000)
    throw "$What did not end within $Seconds s."
}

# Runs every cleanup step also when an earlier one fails, and returns what failed. Once the
# engine has ended, its output pipe is closed, so even a progress line can fail.
function Invoke-LoadCleanup([scriptblock[]]$Steps) {
    $failures = @()
    foreach ($step in $Steps) {
        try {
            $null = & $step
        }
        catch {
            $failures += $_.Exception.Message
        }
    }
    , $failures
}
