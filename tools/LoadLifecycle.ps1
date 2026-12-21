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
