# Only dot-sourced by an isolated Test-Load run, whose own functions replace those of the same name.

function New-IntegratedSocialEnvironment([string]$Key) {
    $password = [Guid]::NewGuid().ToString("N")
    $sql = "CREATE ROLE benchmark_social LOGIN PASSWORD '$password';`nCREATE DATABASE benchmark_social OWNER benchmark_social;"
    # Windows PowerShell 5.1 turns native stderr into errors under "Stop". The exit code decides.
    $ErrorActionPreference = "Continue"
    $sql | & docker compose -f $composeFile exec -T postgres psql -X -v ON_ERROR_STOP=1 -U shooter_mmo_stack_stress -d shooter_mmo_stack_stress_test *> $null
    if ($LASTEXITCODE -ne 0) { throw "Cannot create isolated SocialService database." }
    @{
        DOTNET_ENVIRONMENT = "Development"
        ASPNETCORE_URLS = "http://127.0.0.1:5510"
        Social__ServiceKey = $Key
        Social__DirectoryServiceBaseUrl = $loadPlan.directoryServiceUrl
        ConnectionStrings__Social = "Host=127.0.0.1;Port=56432;Database=benchmark_social;Username=benchmark_social;Password=$password"
    }
}

function Set-IntegratedMarker([string]$Name, [string]$Value = "ok") {
    $path = Join-Path $runFolder $Name
    [IO.File]::WriteAllText("$path.tmp", $Value)
    [IO.File]::Move("$path.tmp", $path)
}

function Wait-IntegratedMarker([string]$Name, [int]$Seconds) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path -LiteralPath (Join-Path $runFolder $Name))) {
        Assert-LoadActive
        if ($Name -ne "client.done" -and (Test-Path -LiteralPath (Join-Path $runFolder "generator.done"))) {
            throw "Load generator stopped before player admission."
        }
        if ($watch.Elapsed.TotalSeconds -gt $Seconds) { throw "Timed out waiting for $Name." }
        # A dead proxy is a fault of the measurement, not of the game.
        if ($proxy -and $proxy.HasExited) { throw "The network impairment proxy ended while waiting for $Name." }
        if ($directoryService.HasExited -or $gameService.HasExited -or $worker.HasExited -or $social.HasExited) {
            Save-LoadCrash $runFolder "A service ended while waiting for $Name"
            throw "Service stopped during $Name."
        }
        Start-Sleep -Milliseconds 250
    }
}

function Start-IntegratedPlayers {
    Set-IntegratedMarker "generator.start" "[$($gameService.Id),$($worker.Id),$($directoryService.Id)]"
    foreach ($role in "BenchA", "BenchB") {
        Wait-IntegratedMarker "$role.request" 480
        Grant-RouteSword $gameServiceExe ([IO.File]::ReadAllText((Join-Path $runFolder "$role.request"))) $gameEnvironment $repositoryRoot
        Set-IntegratedMarker "$role.granted"
    }
    Wait-IntegratedMarker "BenchA.ready" 150
    Wait-IntegratedMarker "BenchB.ready" 150
    Set-IntegratedMarker "admit"
}

# The first cleanup step, while the services still run: whether a service ended before the players
# noticed, and whether a player failed.
function Save-IntegratedFailure {
    if (Test-Path -LiteralPath (Join-Path $runFolder "go")) {
        try {
            Assert-ServicesAlive $runFolder ([ordered]@{ SimulationWorker = $worker; GameService = $gameService; DirectoryService = $directoryService; SocialService = $social }) "during the run"
            Save-PlayerFailure $runFolder $proxy
        }
        catch {
            # The crash marker says it to the engine.
            Write-Step "WARNING: $($_.Exception.Message)"
        }
    }
}

# When the steady load began and ended, as far as it came.
function Get-IntegratedTimes {
    foreach ($name in "go", "steady.ended") {
        $path = Join-Path $runFolder $name
        if (Test-Path -LiteralPath $path) { [IO.File]::GetLastWriteTimeUtc($path) }
    }
}

function Complete-IntegratedPlayers {
    if (-not (Test-Path -LiteralPath (Join-Path $runFolder "go"))) {
        throw "Generator stopped before reaching steady load."
    }
    if (-not (Test-Path -LiteralPath (Join-Path $runFolder "steady.ended"))) {
        throw "Generator stopped before the end of the steady load."
    }
    Set-IntegratedMarker "finish"
    Wait-IntegratedMarker "client.done" 180
    if (-not (Test-HttpReady "http://127.0.0.1:5510/health/game")) {
        throw "SocialService lost DirectoryService."
    }
    Set-IntegratedMarker "social.checked"
    # Allow one full worker measurement interval after the last graceful departure.
    Start-Sleep -Seconds 12
}
