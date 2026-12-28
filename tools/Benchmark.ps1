# Run from the repository root. See docs/BENCHMARK.md.
[CmdletBinding(DefaultParameterSetName = 'Plan')]
param(
    [string]$Suite = 'v1',
    # Measure at once on a busy computer. Disturbed attempts count, but the run gets a warning.
    [switch]$NoWait,
    [Parameter(ParameterSetName = 'Plan')][switch]$Plan,
    [Parameter(ParameterSetName = 'LivePlan')][switch]$PlanEndToEnd,
    [Parameter(ParameterSetName = 'Live', Mandatory = $true)][string]$EndToEnd,
    [Parameter(ParameterSetName = 'Live')][string]$Network = 'normal',
    [Parameter(ParameterSetName = 'Live')][switch]$Distributed,
    [Parameter(ParameterSetName = 'Participant', Mandatory = $true)][ValidateSet('client','generator')][string]$Participant,
    [Parameter(ParameterSetName = 'Participant', Mandatory = $true)][string]$RunDirectory,
    [Parameter(ParameterSetName = 'Target')][string[]]$Target1000,
    [Parameter(ParameterSetName = 'Quick')][switch]$Quick,
    [Parameter(ParameterSetName = 'Standard')][switch]$Standard,
    [Parameter(ParameterSetName = 'Full')][switch]$Full,
    [Parameter(ParameterSetName = 'Endurance')][switch]$Endurance,
    [Parameter(ParameterSetName = 'Server')][switch]$Server,
    [Parameter(ParameterSetName = 'Client')][switch]$Client,
    [Parameter(ParameterSetName = 'LiveArea')][switch]$Live,
    [Parameter(ParameterSetName = 'Category')][string]$Category,
    [Parameter(ParameterSetName = 'Task')][string]$Scenario,
    [Parameter(ParameterSetName = 'Study')][string]$Study,
    [Parameter(ParameterSetName = 'PlanStudy')][string]$PlanStudy,
    [Parameter(ParameterSetName = 'Analyze')][string[]]$Analyze,
    [Parameter(ParameterSetName = 'Resume')][string]$Resume,
    [Parameter(ParameterSetName = 'Rescore')][string]$Rescore,
    [Parameter(ParameterSetName = 'Import')][string[]]$Import,
    [Parameter(ParameterSetName = 'Compare')][string[]]$Compare,
    [Parameter(ParameterSetName = 'SetBaseline')][string]$SetBaseline,
    [Parameter(ParameterSetName = 'Dashboard')][switch]$Dashboard,
    [Parameter(ParameterSetName = 'Dashboard')][string]$Run,
    # The benchmark page of the control panel, with buttons for Quick, Standard and Full.
    [Parameter(ParameterSetName = 'Panel', Mandatory = $true)][switch]$Panel,
    [Parameter(ParameterSetName = 'Panel')][switch]$NoBrowser,
    [Parameter(ParameterSetName = 'Freeze')][switch]$Freeze,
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
    'Standard' { 'run', $Suite, 'standard' }
    'Full' { 'run', $Suite, 'full' }
    'Endurance' { 'run', $Suite, 'study.endurance' }
    'Server' { 'run', $Suite, 'area.server' }
    'Client' { 'run', $Suite, 'area.client' }
    'LiveArea' { 'run', $Suite, 'area.end-to-end' }
    'Category' { 'run', $Suite, "category.$Category" }
    'Task' { 'run', $Suite, $Scenario }
    'Study' { 'run', $Suite, "study.$Study" }
    'PlanStudy' { 'plan', $Suite, "study.$PlanStudy" }
    'Analyze' { 'analyze'; $Analyze }
    'Resume' { 'resume', $Suite, $Resume }
    'Rescore' { 'rescore', $Rescore }
    'Import' { 'import'; $Import }
    'Compare' { 'compare'; $Compare }
    'SetBaseline' { 'set-baseline', $SetBaseline }
    'Dashboard' { 'dashboard'; if ($Run) { $Run } }
    'Freeze' { 'freeze', $Suite }
    'History' { 'history' }
    'Rebuild' { 'rebuild' }
    'ResultSchema' { 'result-schema' }
    'Schema' { 'schema' }
    default { 'plan', $Suite, 'full' }
}
if ($NoWait) {
    if ($arguments[0] -notin 'run', 'resume') { throw '-NoWait applies only to a run of the suite.' }
    $arguments += 'no-wait'
}

Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    if ($Panel) {
        & (Join-Path $PSScriptRoot 'ControlPanel.ps1') -Page Benchmark -Suite $Suite -NoBrowser:$NoBrowser
        $code = $LASTEXITCODE
    }
    else {
        & dotnet run --project tools/Benchmark -c Release --no-launch-profile -- @arguments
        $code = $LASTEXITCODE
    }
}
finally {
    Pop-Location
}
exit $code
