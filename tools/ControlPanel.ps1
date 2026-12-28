# The control panel of the game on this computer. See docs/CONTROL_PANEL.md.
[CmdletBinding()]
param(
    [ValidateSet('Admin', 'Operations', 'Benchmark')][string]$Page = 'Admin',
    # The suite that the buttons of the Benchmark page run.
    [string]$Suite = 'v1',
    [switch]$NoBrowser
)
$ErrorActionPreference = 'Stop'

Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $address = 'http://127.0.0.1:5590/'
    $name = $Page.ToLowerInvariant()
    $open = $null
    try { $open = Invoke-RestMethod "${address}api/panel" -TimeoutSec 3 } catch { }
    if ($open) {
        if ($open.root -ne (Get-Location).Path) { throw "The control panel of $($open.root) is open. Close it first." }
        Write-Host "The control panel is already open: $address$name/"
        if (-not $NoBrowser) { Start-Process "$address$name/" }
        exit 0
    }
    & dotnet build tools/ControlPanel -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    # The panel stays open for hours, so it runs from a copy that no later build has to replace.
    $copy = 'artifacts/control-panel'
    if (Test-Path $copy) { Remove-Item $copy -Recurse -Force }
    Copy-Item tools/ControlPanel/bin/Release/net10.0 $copy -Recurse
    & "$copy/Mmorpg.Tools.ControlPanel.exe" $name $Suite $(if ($NoBrowser) { 'no-browser' } else { 'browser' })
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
