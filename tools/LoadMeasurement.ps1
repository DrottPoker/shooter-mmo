# What tools/Measure-SocialInstances.ps1 and tools/Measure-Directory.ps1 share. Dot-source it.

# Windows PowerShell 5.1 turns native stderr into errors under "Stop" once it is redirected, and docker
# compose writes its progress there. So native commands run with errors suspended and their exit code
# decides, as in tools/Test-Changes.ps1. The output goes to the console.
function Invoke-Native([string]$FilePath, [string[]]$ArgumentList) {
    $ErrorActionPreference = "Continue"
    & $FilePath @ArgumentList 2>&1 | ForEach-Object { Write-Host "$_" }
    $LASTEXITCODE
}

# The lines that a native command wrote to stdout. It throws when the command fails.
function Get-NativeLines([string]$FilePath, [string[]]$ArgumentList) {
    $ErrorActionPreference = "Continue"
    $lines = @(& $FilePath @ArgumentList 2>$null)
    if ($LASTEXITCODE) { throw "$FilePath $($ArgumentList[-1]) failed with exit code $LASTEXITCODE." }
    @($lines | Where-Object { $_ } | ForEach-Object { "$_" })
}

# What the whole computer does now, with the programs that use the most.
function Get-ComputerUse {
    $before = @{}
    foreach ($process in Get-Process) { $before[$process.Id] = $process.CPU }
    Start-Sleep -Seconds 3
    $used = foreach ($process in Get-Process) {
        if ($before.ContainsKey($process.Id) -and $null -ne $process.CPU) {
            [pscustomobject]@{ Name = $process.ProcessName; Processors = ($process.CPU - $before[$process.Id]) / 3 }
        }
    }
    [ordered]@{
        freeGigabytes = [math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1MB, 1)
        processors = [math]::Round(($used | Measure-Object Processors -Sum).Sum, 1)
        programs = @($used | Group-Object Name | ForEach-Object {
            [ordered]@{ name = $_.Name; processors = [math]::Round(($_.Group | Measure-Object Processors -Sum).Sum, 1) }
        } | Where-Object { $_.processors -ge 0.3 } | Sort-Object { -$_.processors })
    }
}

# Says what the computer does, and refuses a run that it has too little memory for.
function Assert-ComputerReady([double]$NeededGigabytes, [bool]$AllowLowMemory) {
    $use = Get-ComputerUse
    Write-Host "Before the run: $($use.freeGigabytes) GB free, other programs use $($use.processors) of $([Environment]::ProcessorCount) processors: $(($use.programs | ForEach-Object { "$($_.name) $($_.processors)" }) -join ', ')."
    if ($use.freeGigabytes -lt $NeededGigabytes -and -not $AllowLowMemory) {
        throw "This load run needs $NeededGigabytes GB of free memory, and $($use.freeGigabytes) GB are free. Close other programs first."
    }

    $use
}

# The compose arguments of the test database and Redis. The main checkout has the only .env.
function Get-TestCompose([string]$Root) {
    $git = Get-NativeLines "git" @("-C", $Root, "rev-parse", "--path-format=absolute", "--git-common-dir")
    $envFile = Join-Path (Split-Path -Parent $git) ".env"
    @("compose", "--env-file", $envFile, "-f", (Join-Path $Root "docker-compose.test.yml"))
}

# Sets a variable of the tests from the .env, unless the caller did. The value is never shown.
function Set-TestVariable([string]$EnvFile, [string]$Name) {
    if (-not [Environment]::GetEnvironmentVariable($Name)) {
        $line = Get-Content -LiteralPath $EnvFile | Where-Object { $_ -like "$Name=*" } | Select-Object -First 1
        if (-not $line) { throw "Configure $Name as tests/README.md describes." }
        [Environment]::SetEnvironmentVariable($Name, $line.Split("=", 2)[1].Trim())
    }
}

# Starts the services that do not run, and returns whether it did.
function Start-TestServices([string[]]$Compose, [string[]]$Services) {
    $running = @(Get-NativeLines "docker" ($Compose + @("ps", "--status", "running", "--services")))
    if (@($Services | Where-Object { $running -notcontains $_ }).Count -eq 0) { return $false }
    if ($running.Count) { throw "Some of the test containers run and others do not. Another run may be using them, so wait for it to end." }
    if (Invoke-Native "docker" ($Compose + @("up", "-d", "--wait") + $Services)) {
        Stop-TestServices $Compose
        throw "Could not start the test containers."
    }

    $true
}

function Stop-TestServices([string[]]$Compose) {
    if (Invoke-Native "docker" ($Compose + "down")) { throw "Could not stop the test containers." }
}

function Get-TestContainer([string[]]$Compose, [string]$Service) {
    @(Get-NativeLines "docker" ($Compose + @("ps", "-q", $Service)))[0]
}

function Build-LoadTest([string]$Project) {
    if (Invoke-Native "dotnet" @("build", $Project, "-c", "Release", "--verbosity", "quiet", "--nologo")) { throw "The tests did not build." }
}

# Runs one measurement, keeps its output in a log, and shows why it failed.
function Invoke-LoadTest([string]$Project, [string]$Test, [string]$Result, [string]$Log) {
    $ErrorActionPreference = "Continue"
    dotnet test $Project -c Release --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~$Test" *> $Log
    $ErrorActionPreference = "Stop"
    if ($LASTEXITCODE -or -not (Test-Path -LiteralPath $Result)) {
        (Select-String -LiteralPath $Log -Pattern "Error Message:" -Context 0, 8 | Out-String).Trim() | Write-Host
        throw "The load run did not complete. $Log"
    }

    Get-Content -LiteralPath $Result -Raw | ConvertFrom-Json
}
