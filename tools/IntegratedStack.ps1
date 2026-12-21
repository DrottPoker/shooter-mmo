# Only dot-sourced by an isolated Test-Load run.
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
        Social__GameServiceBaseUrl = $loadPlan.gameServiceUrl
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
        if ($gameService.HasExited -or $worker.HasExited -or $social.HasExited -or ($proxy -and $proxy.HasExited)) {
            Save-LoadCrash $runFolder "A service ended while waiting for $Name"
            throw "Service stopped during $Name."
        }
        Start-Sleep -Milliseconds 250
    }
}

function Start-IntegratedPlayers {
    Set-IntegratedMarker "generator.start" "[$($gameService.Id),$($worker.Id)]"
    Wait-IntegratedMarker "BenchA.request" 480
    $id = [Guid]::ParseExact([IO.File]::ReadAllText((Join-Path $runFolder "BenchA.request")), "D")
    $info = [Diagnostics.ProcessStartInfo]::new($gameServiceExe, "--dev-items-grant $id weapon.iron_sword 1 permanent")
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($key in $gameEnvironment.Keys) { $info.EnvironmentVariables[$key] = $gameEnvironment[$key] }
    $info.EnvironmentVariables["ASPNETCORE_ENVIRONMENT"] = "Development"
    $grant = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $grant.StandardOutput.BaseStream.CopyToAsync([IO.Stream]::Null)
        $stderr = $grant.StandardError.BaseStream.CopyToAsync([IO.Stream]::Null)
        if (-not $grant.WaitForExit(60000)) { throw "Equipment grant timed out." }
        $stdout.Wait()
        $stderr.Wait()
        if ($grant.ExitCode -ne 0) { throw "Equipment grant failed." }
    }
    finally {
        if (-not $grant.HasExited) { $grant.Kill() }
        $grant.Dispose()
    }
    Set-IntegratedMarker "BenchA.granted"
    Wait-IntegratedMarker "BenchA.ready" 150
    Wait-IntegratedMarker "BenchB.ready" 150
    Set-IntegratedMarker "admit"
}

function Complete-IntegratedPlayers {
    if (-not (Test-Path -LiteralPath (Join-Path $runFolder "go"))) {
        throw "Generator stopped before reaching steady load."
    }
    Set-IntegratedMarker "finish"
    Wait-IntegratedMarker "client.done" 180
    if (-not (Test-HttpReady "http://127.0.0.1:5510/health/game")) {
        throw "SocialService lost GameService."
    }
    Set-IntegratedMarker "social.checked"
    # Allow one full worker measurement interval after the last graceful departure.
    Start-Sleep -Seconds 12
}
