# Measure what one and several SocialService processes carry, each with the same number of processors.
param(
    [ValidateRange(1, 4)][int[]]$Instances = @(1, 2),
    [ValidateRange(100, 100000)][int]$Players = 10000,
    [ValidateRange(2, 200)][int]$Friends = 20,
    [ValidateRange(2, 600)][int]$Seconds = 10,
    [ValidateRange(1, 8)][int]$Processors = 2,
    [ValidateRange(1, 20000)][int]$Concurrency = 1000,
    # The part of the private messages in the phase normal that goes to players who are no friends.
    [ValidateRange(0, 1)][double]$StrangerShare = 0.2,
    # How many times what so many players do in the phase normal. It finds a limit with less memory.
    [ValidateRange(1, 10)][int]$Multiple = 1,
    # What to measure after everyone has connected.
    [ValidateSet("presence", "mail", "normal presence", "normal mail", "normal")]
    [string[]]$Phases = @("presence", "mail", "normal presence", "normal mail", "normal"),
    # Another release's Mmorpg.SocialService.dll, to compare with.
    [string]$Assembly,
    # Through the deployed proxy, with at most 10,000 players.
    [switch]$Proxy,
    # Let the services use slower processors too when there are too few fast ones.
    [switch]$MixedProcessors,
    # A short check that the measurement itself works needs no quiet computer.
    [switch]$AllowLowMemory
)

$ErrorActionPreference = "Stop"
if ($Friends % 2 -or $Friends -ge $Players) { throw "Choose an even number of Friends below Players." }
if ($Proxy -and $Players -gt 10000) { throw "Choose at most 10000 Players through the proxy." }
if ($Assembly) { $Assembly = (Resolve-Path -LiteralPath $Assembly).Path }

. (Join-Path $PSScriptRoot "LoadMeasurement.ps1")
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$project = Join-Path $root "tests/Server/Mmorpg.SocialService.Tests"
$folder = Join-Path $root ("artifacts/social/" + (Get-Date -Format "yyyyMMdd-HHmmss-fff") + "-instances")
$compose = Get-TestCompose $root
$started = $false
$settings = [ordered]@{
    PLAYERS = $Players
    FRIENDS = $Friends
    SECONDS = $Seconds
    PROCESSORS = $Processors
    CONCURRENCY = $Concurrency
    STRANGER_SHARE = $StrangerShare.ToString([Globalization.CultureInfo]::InvariantCulture)
    MULTIPLE = $Multiple
    PHASES = $Phases -join ","
    PROXY = [int]$Proxy.IsPresent
    MIXED_PROCESSORS = [int]$MixedProcessors.IsPresent
    CONTAINER = ""
}
$previous = @{}
foreach ($name in @("MMORPG_TEST_POSTGRES", "MMORPG_SOCIAL_ASSEMBLY", "MMORPG_SOCIAL_LOAD_INSTANCES", "MMORPG_SOCIAL_LOAD_RESULT") +
    @($settings.Keys | ForEach-Object { "MMORPG_SOCIAL_LOAD_$_" })) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name)
}

try {
    # The clients, the services and the database need memory for every connection.
    $needed = [math]::Max(8, [math]::Round(6 + $Players * 90KB / 1GB, 1))
    $computer = Assert-ComputerReady $needed $AllowLowMemory.IsPresent
    if (-not $env:MMORPG_TEST_POSTGRES) {
        Set-TestVariable $compose[2] "MMORPG_TEST_POSTGRES"
        $started = Start-TestServices $compose @("postgres")
        $settings.CONTAINER = Get-TestContainer $compose "postgres"
    }

    Build-LoadTest $project
    $env:MMORPG_SOCIAL_ASSEMBLY = $Assembly
    foreach ($name in $settings.Keys) { [Environment]::SetEnvironmentVariable("MMORPG_SOCIAL_LOAD_$name", "$($settings[$name])") }
    $null = New-Item -ItemType Directory -Path $folder
    $computer | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $folder "computer.json")

    foreach ($count in $Instances) {
        $env:MMORPG_SOCIAL_LOAD_INSTANCES = "$count"
        $env:MMORPG_SOCIAL_LOAD_RESULT = Join-Path $folder "instances-$count.json"
        $result = Invoke-LoadTest $project "MeasureSocialInstances" $env:MMORPG_SOCIAL_LOAD_RESULT (Join-Path $folder "instances-$count.log")
        Write-Host "$count instance(s) with $Processors processors each, $Players players with $Friends friends, $($result.bytesPerConnection) bytes per connection. $env:MMORPG_SOCIAL_LOAD_RESULT"
        $result.phases | Format-Table name, held, samples, perSecond, p50Ms, p95Ms, p99Ms,
            @{ Label = "slowest p99 ms"; Expression = { ($_.latencies.PSObject.Properties.Value.p99Ms | Measure-Object -Maximum).Maximum } },
            @{ Label = "processors"; Expression = { $_.processors -join " + " } }, databaseProcessors,
            @{ Label = "MB"; Expression = { $_.megabytes -join " + " } },
            @{ Label = "proxy"; Expression = { $_.proxy.processors } } -AutoSize | Out-String -Width 200 | Write-Host
        $result.phases | Where-Object { -not $_.held } | ForEach-Object { Write-Host "$($_.name) did not hold: $($_.why)." }
    }
}
finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
    if ($started) { Stop-TestServices $compose }
}
