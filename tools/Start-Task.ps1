# Preflight after fetching origin. Paths are optional repository-relative task inputs.
param(
    [ValidateSet('Fix', 'Feature', 'System', 'Architecture', 'Visual')]
    [string]$Scope = 'Fix',
    [string[]]$Path = @()
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/UnityCommon.ps1"
. "$PSScriptRoot/PullRequestCommon.ps1"
. "$PSScriptRoot/ci/Delivery.ps1"

function Show-Checkout([string]$Root) {
    $local = @(Invoke-Git -C $Root status --porcelain --untracked-files=all)
    Write-Host "$Root - $($local.Count) local changes"
    foreach ($line in $local) {
        $file = $line.Substring(3)
        $overlap = @($Path | Where-Object { $file -eq $_ -or $file.StartsWith($_.TrimEnd('/') + '/') })
        if ($overlap.Count) { Write-Warning "Task overlap: $file" }
        else { Write-Host "  $line" }
    }
    $log = Join-Path $Root 'TestResults/checks.log'
    if (Test-Path -LiteralPath $log) {
        $failed = @(Select-String -LiteralPath $log -Pattern '^  FAILED\s+|^Result: .*failed')
        if ($failed.Count) {
            Write-Warning "Previous failures in $log (historical only)"
            $failed | ForEach-Object { Write-Host $_.Line }
            Get-CheckFailures $log | ForEach-Object { Write-Host "  $_" }
        }
    }
    $project = Join-Path $Root 'src/Client'
    if (Test-UnityProjectOpen $project) { Write-Host "Open Unity project: $project" }
}

Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $branch = Invoke-Git branch --show-current
    $base = Invoke-Git rev-parse --verify origin/development
    $behind, $ahead = (Invoke-Git rev-list --left-right --count origin/development...HEAD) -split '\s+'
    Write-Host "$branch vs origin/development - $behind behind, $ahead ahead"
    if ([int]$behind) { Write-Warning 'Start new tasks at origin/development.' }
    $main = Split-Path (Split-Path (Get-DeliveryDirectory) -Parent) -Parent
    Show-Checkout $PWD.Path
    if ([IO.Path]::GetFullPath($main) -ne $PWD.Path) { Show-Checkout $main }

    foreach ($tool in 'git', 'gh', 'dotnet', 'docker', 'unity', 'python') {
        if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { Write-Warning "Unavailable: $tool" }
    }
    $version = Get-UnityRequiredVersion 'src/Client'
    $editor = Get-UnityEditorPath $env:UNITY_EDITOR_PATH $version
    if (-not $editor -or -not (Test-Path -LiteralPath $editor)) { Write-Warning "Missing Unity $version" }
    else { Write-Host "Required Unity $version at $editor" }
    if ($env:OS -eq 'Windows_NT') {
        foreach ($process in @(Get-Process -Name Unity -ErrorAction SilentlyContinue)) {
            if ($process.Path -and $editor -and $process.Path -ne $editor) {
                Write-Warning "Another Editor installation is running (PID $($process.Id)). Check the target project."
            }
        }
    }
    if (Get-Command dotnet -ErrorAction SilentlyContinue) {
        $sdk = Invoke-NativeCommand dotnet @('--version')
        if ($sdk.ExitCode) { Write-Warning 'The pinned SDK could not be resolved.' }
        else { Write-Host "Resolved SDK $($sdk.Output)" }
    }
    if (Get-Command docker -ErrorAction SilentlyContinue) {
        $daemon = Invoke-NativeCommand docker @('version', '--format', '{{.Server.Version}}')
        if ($daemon.ExitCode) { Write-Warning 'Docker Engine unavailable.' }
        else { Write-Host "Docker Engine $($daemon.Output)" }
    }
    if (!(Test-Path .env) -and !(Test-Path (Join-Path $main '.env'))) { Write-Warning 'No local stack environment.' }
    # DirectoryService, the GameService of the first Shard Group, and SocialService.
    foreach ($port in 5000, 5020, 5010) {
        try {
            $response = Invoke-WebRequest "http://127.0.0.1:$port/health/ready" -UseBasicParsing -TimeoutSec 2 -MaximumRedirection 0
            Write-Host "Local port $port readiness $($response.StatusCode)"
        }
        catch { Write-Host "Local port $port not ready" }
    }
    try {
        $shards = Invoke-RestMethod 'http://127.0.0.1:5000/api/shards' -TimeoutSec 2 -MaximumRedirection 0
        foreach ($id in 'local-shard-1', 'local-shard-2') {
            $online = @($shards | Where-Object { $_.id -eq $id -and $_.isOnline }).Count -gt 0
            Write-Host "$id online: $online"
        }
    }
    catch { Write-Host 'No local shard list available.' }
    $plan = @{
        Fix = 'Reproduce, find cause and add a regression check.'
        Feature = 'Map affected callers, data, tests and rollout.'
        System = 'Define authority, dependencies, contract, failure modes and tests.'
        Architecture = 'Record decision, compatibility, migration, rollback and tests.'
        Visual = 'Define visual intent, screen sizes, checkpoints and manual review.'
    }
    Write-Host "$Scope - $($plan[$Scope])"
    Write-DeliveryEvent start @{ scope = $Scope; base = $base }
}
finally { Pop-Location }
