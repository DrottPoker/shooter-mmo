# Waits until other programs leave this computer alone, for the benchmark engine before each attempt.
#
# Exit codes: 0 the computer is quiet, 1 it was not within the time.
param(
    [Parameter(Mandatory = $true)]
    [double]$Processors,
    [Parameter(Mandatory = $true)]
    [double]$GraphicsPercent,
    # The benchmark engine. Everything below it belongs to the measurement.
    [Parameter(Mandatory = $true)]
    [int]$OwnerProcessId,
    [int]$TimeoutMinutes = 120
)

$ErrorActionPreference = "Stop"
$StackStepPrefix = "quiet"
. (Join-Path $PSScriptRoot "LocalStackCommon.ps1")
. (Join-Path $PSScriptRoot "LoadMonitor.ps1")

try {
    Wait-QuietMachine (Join-Path (Split-Path -Parent $PSScriptRoot) "src\Client") $OwnerProcessId $Processors $GraphicsPercent $TimeoutMinutes 3
}
catch {
    Write-Step $_.Exception.Message
    exit 1
}
exit 0
