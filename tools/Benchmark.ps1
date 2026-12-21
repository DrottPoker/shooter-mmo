# Run from the repository root. See docs/BENCHMARK.md.
[CmdletBinding(DefaultParameterSetName = 'Plan')]
param(
    [string]$Suite = 'v1',
    [Parameter(ParameterSetName = 'Plan')][switch]$Plan,
    [Parameter(ParameterSetName = 'LivePlan')][switch]$PlanEndToEnd,
    [Parameter(ParameterSetName = 'Live', Mandatory = $true)][string]$EndToEnd,
    [Parameter(ParameterSetName = 'Live')][string]$Network = 'normal',
    [Parameter(ParameterSetName = 'Live')][switch]$Distributed,
    [Parameter(ParameterSetName = 'Participant', Mandatory = $true)][ValidateSet('client','generator')][string]$Participant,
    [Parameter(ParameterSetName = 'Participant', Mandatory = $true)][string]$RunDirectory,
    [Parameter(ParameterSetName = 'Target')][string[]]$Target1000,
    [Parameter(ParameterSetName = 'Quick')][switch]$Quick,
    [Parameter(ParameterSetName = 'Full')][switch]$Full,
    [Parameter(ParameterSetName = 'Task')][string]$Scenario,
    [Parameter(ParameterSetName = 'Study')][string]$Study,
    [Parameter(ParameterSetName = 'PlanStudy')][string]$PlanStudy,
    [Parameter(ParameterSetName = 'Analyze')][string[]]$Analyze,
    [Parameter(ParameterSetName = 'Resume')][string]$Resume,
    [Parameter(ParameterSetName = 'Rescore')][string]$Rescore,
    [Parameter(ParameterSetName = 'Import')][string[]]$Import,
    [Parameter(ParameterSetName = 'Compare')][string[]]$Compare,
    [Parameter(ParameterSetName = 'History')][switch]$History,
    [Parameter(ParameterSetName = 'Rebuild')][switch]$RebuildIndex,
    [Parameter(ParameterSetName = 'ResultSchema')][switch]$ResultSchema,
    [Parameter(ParameterSetName = 'Schema')][switch]$Schema
)
$ErrorActionPreference = 'Stop'
[string[]]$arguments = switch ($PSCmdlet.ParameterSetName) {
    'Quick' { 'run', $Suite, 'quick' }
    'LivePlan' { 'live-plan', $Suite }
    'Live' { 'live', $Suite, $EndToEnd, $Network, $(if ($Distributed) { 'distributed' } else { 'local' }) }
    'Participant' { 'participate', $Participant, $RunDirectory }
    'Target' { 'target'; $Suite; $Target1000 }
    'Full' { 'run', $Suite, 'full' }
    'Task' { 'run', $Suite, $Scenario }
    'Study' { 'run', $Suite, "study.$Study" }
    'PlanStudy' { 'plan', $Suite, "study.$PlanStudy" }
    'Analyze' { 'analyze'; $Analyze }
    'Resume' { 'resume', $Suite, $Resume }
    'Rescore' { 'rescore', $Rescore }
    'Import' { 'import'; $Import }
    'Compare' { 'compare'; $Compare }
    'History' { 'history' }
    'Rebuild' { 'rebuild' }
    'ResultSchema' { 'result-schema' }
    'Schema' { 'schema' }
    default { 'plan', $Suite, 'full' }
}

Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    & dotnet run --project tools/Benchmark -c Release --no-launch-profile -- @arguments
    $code = $LASTEXITCODE
}
finally {
    Pop-Location
}
exit $code
