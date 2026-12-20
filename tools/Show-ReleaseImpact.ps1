# Compare committed snapshots. Never assume a development branch is deployed.
param(
    [Parameter(Mandatory = $true)][string]$Base,
    [string]$Head = 'HEAD',
    [switch]$Json
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/PullRequestCommon.ps1"
. "$PSScriptRoot/ci/ReleaseImpact.ps1"
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    if (@(Invoke-Git status --porcelain --untracked-files=normal).Count) {
        throw 'Commit or isolate local changes first. Release analysis compares committed snapshots.'
    }
    $report = Get-ReleaseImpact $Base $Head
    if ($Json) { $report | ConvertTo-Json -Depth 4 }
    else { Format-ReleaseImpact $report }
}
finally { Pop-Location }
