# With no base, discover the running services and published player.
[CmdletBinding(DefaultParameterSetName = 'Running')]
param(
    [Parameter(Mandatory = $true, ParameterSetName = 'Diff')][string]$Base,
    [Parameter(ParameterSetName = 'Running')][ValidateSet('Local', 'Deploy')][string]$Stack = 'Local',
    [Parameter(ParameterSetName = 'Running')][ValidatePattern('^[a-z0-9][a-z0-9-]{0,63}$')][string]$Environment = 'local',
    [string]$Head = 'HEAD',
    [switch]$Json
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/PullRequestCommon.ps1"
. "$PSScriptRoot/ci/ReleaseImpact.ps1"
. "$PSScriptRoot/ci/ReleaseVersions.ps1"
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $dirty = @(Invoke-Git status --porcelain --untracked-files=normal).Count -gt 0
    if ($Base -and $dirty) {
        throw 'Commit or isolate local changes first. Release analysis compares committed snapshots.'
    }
    if ($Base) {
        $report = Get-ReleaseImpact $Base $Head
        if (!$Json) { Format-ReleaseImpact $report }
    }
    else {
        $versions = @(if ($Stack -eq 'Local') { & "$PSScriptRoot/LocalStack.ps1" Versions }
            else {
                . "$PSScriptRoot/DeployStackCommon.ps1"
                Get-DeployVersions $script:DeployProject
            })
        $folder = Join-Path (Get-Location).Path "artifacts/published/$Environment"
        $versions += [pscustomobject]@{ Name = 'Client'; Component = 'Client'; Version = Get-PublishedVersion $folder $Environment }
        $report = Get-RunningReleaseImpact $versions $Head $Stack $Environment -Dirty:$dirty
        if (!$Json) { Format-RunningReleaseImpact $report }
    }
    if ($Json) { $report | ConvertTo-Json -Depth 6 }
}
finally { Pop-Location }
