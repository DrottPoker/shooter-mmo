# Only the Unity runner owns TestResults/Unity. It runs after the Release build,
# while dotnet test --no-build writes TRX files in the individual project folders.
function Start-UnityCheck([string]$Tools) {
    Start-Job -ArgumentList $Tools, (Get-Process -Id $PID).Path -ScriptBlock {
        param($tools, $shell)
        Set-Location -LiteralPath (Split-Path -Parent $tools) -ErrorAction Stop
        & $shell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $tools "Run-UnityEditorTests.ps1") 2>&1
        $code = $LASTEXITCODE
        if ($code -eq 3) {
            & $shell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $tools "Run-UnityTests.ps1") 2>&1
            $code = $LASTEXITCODE
        }
        [pscustomobject]@{ UnityExitCode = $code }
    }
}

function Receive-UnityCheck($Job) {
    $output = @(Receive-Job -Job $Job -Wait -ErrorAction Stop)
    foreach ($entry in $output) {
        if ($null -eq $entry.UnityExitCode) { Write-Host "$entry" }
    }
    if ($Job.State -ne "Completed" -or $output.Count -eq 0 -or $null -eq $output[-1].UnityExitCode) {
        throw "The Unity worker did not report a result."
    }
    return $output[-1].UnityExitCode -eq 0
}

function Close-UnityCheck($Job) {
    # Wait even on a backend exception so Unity can finish restoring the checkout.
    $null = Wait-Job -Job $Job
    Remove-Job -Job $Job
}
