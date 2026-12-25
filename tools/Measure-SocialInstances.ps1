# Measure what one and several SocialService processes carry, each with the same number of processors.
param(
    [ValidateRange(1, 4)][int[]]$Instances = @(1, 2),
    [ValidateRange(100, 60000)][int]$Players = 10000,
    [ValidateRange(2, 200)][int]$Friends = 20,
    [ValidateRange(2, 600)][int]$Seconds = 10,
    [ValidateRange(1, 8)][int]$Processors = 2,
    [ValidateRange(1, 20000)][int]$Concurrency = 1000,
    # Another release's Mmorpg.SocialService.dll, to compare with.
    [string]$Assembly,
    # A short check that the measurement itself works needs no quiet computer.
    [switch]$AllowLowMemory
)

$ErrorActionPreference = "Stop"
if ($Friends % 2 -or $Friends -ge $Players) { throw "Choose an even number of Friends below Players." }
if ($Assembly) { $Assembly = (Resolve-Path -LiteralPath $Assembly).Path }

$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$project = Join-Path $root "tests/Server/Mmorpg.SocialService.Tests"
$folder = Join-Path $root ("artifacts/social/" + (Get-Date -Format "yyyyMMdd-HHmmss-fff") + "-instances")
$envFile = Join-Path (Split-Path -Parent (git -C $root rev-parse --path-format=absolute --git-common-dir)) ".env"
$compose = @("compose", "--env-file", $envFile, "-f", (Join-Path $root "docker-compose.test.yml"))
$started = $false
$settings = "RESULT", "INSTANCES", "PLAYERS", "FRIENDS", "SECONDS", "PROCESSORS", "CONCURRENCY", "CONTAINER" |
    ForEach-Object { "MMORPG_SOCIAL_LOAD_$_" }
$previous = @{}
foreach ($name in @("MMORPG_TEST_POSTGRES", "MMORPG_SOCIAL_ASSEMBLY") + $settings) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name)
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

try {
    $quiet = Get-ComputerUse
    Write-Host "Before the run: $($quiet.freeGigabytes) GB free, other programs use $($quiet.processors) of $([Environment]::ProcessorCount) processors: $(($quiet.programs | ForEach-Object { "$($_.name) $($_.processors)" }) -join ', ')."
    if ($quiet.freeGigabytes -lt 8 -and -not $AllowLowMemory) {
        throw "A load run needs 8 GB of free memory. Close other programs first."
    }

    if (-not $env:MMORPG_TEST_POSTGRES) {
        $line = Get-Content -LiteralPath $envFile | Where-Object { $_ -like "MMORPG_TEST_POSTGRES=*" } | Select-Object -First 1
        if (-not $line) { throw "Configure MMORPG_TEST_POSTGRES as tests/README.md describes." }
        $env:MMORPG_TEST_POSTGRES = $line.Split("=", 2)[1].Trim()
        if (@(docker @compose ps --status running --services) -notcontains "postgres") {
            $started = $true
            docker @compose up -d --wait postgres
            if ($LASTEXITCODE) { throw "Could not start the test database." }
        }
        $env:MMORPG_SOCIAL_LOAD_CONTAINER = "$(docker @compose ps -q postgres)".Trim()
    }

    dotnet build $project -c Release --verbosity quiet --nologo
    if ($LASTEXITCODE) { throw "The tests did not build." }
    $env:MMORPG_SOCIAL_ASSEMBLY = $Assembly
    $env:MMORPG_SOCIAL_LOAD_PLAYERS = "$Players"
    $env:MMORPG_SOCIAL_LOAD_FRIENDS = "$Friends"
    $env:MMORPG_SOCIAL_LOAD_SECONDS = "$Seconds"
    $env:MMORPG_SOCIAL_LOAD_PROCESSORS = "$Processors"
    $env:MMORPG_SOCIAL_LOAD_CONCURRENCY = "$Concurrency"
    $null = New-Item -ItemType Directory -Path $folder
    $quiet | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $folder "computer.json")

    foreach ($count in $Instances) {
        $env:MMORPG_SOCIAL_LOAD_INSTANCES = "$count"
        $env:MMORPG_SOCIAL_LOAD_RESULT = Join-Path $folder "instances-$count.json"
        $log = Join-Path $folder "instances-$count.log"
        # Windows PowerShell would stop at the first error line and hide why the run failed.
        $ErrorActionPreference = "Continue"
        dotnet test $project -c Release --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~MeasureSocialInstances" *> $log
        $ErrorActionPreference = "Stop"
        if ($LASTEXITCODE -or -not (Test-Path -LiteralPath $env:MMORPG_SOCIAL_LOAD_RESULT)) {
            (Select-String -LiteralPath $log -Pattern "Error Message:" -Context 0, 8 | Out-String).Trim() | Write-Host
            throw "The load run with $count did not complete. $log"
        }

        $result = Get-Content -LiteralPath $env:MMORPG_SOCIAL_LOAD_RESULT -Raw | ConvertFrom-Json
        Write-Host "$count instance(s) with $Processors processors each, $Players players with $Friends friends, $($result.bytesPerConnection) bytes per connection. $env:MMORPG_SOCIAL_LOAD_RESULT"
        $result.phases | Format-Table name, samples, perSecond, p50Ms, p95Ms, p99Ms,
            @{ Label = "processors"; Expression = { $_.processors -join " + " } }, databaseProcessors,
            @{ Label = "MB"; Expression = { $_.megabytes -join " + " } } -AutoSize | Out-String -Width 160 | Write-Host
    }
}
finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
    if ($started) {
        docker @compose down
        if ($LASTEXITCODE) { throw "Could not stop the test database." }
    }
}
