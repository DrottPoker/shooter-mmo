# Calculates what a number of players needs from saved measurements. See docs/CAPACITY.md.
[CmdletBinding(DefaultParameterSetName = "Answer")]
param(
    # Without other options this measures nothing: it reads the files of tools/capacity.
    [Parameter(ParameterSetName = "Answer")][string[]]$Players = @("20000", "100000", "1000000"),
    [Parameter(ParameterSetName = "Answer")][int]$PlayersPerShard = 1000,
    [Parameter(ParameterSetName = "Answer")][int]$PlayersPerGroup = 10000,
    # Reads the folder of a measurement into tools/capacity/measurements.json.
    [Parameter(ParameterSetName = "Collect", Mandatory = $true)][string]$Collect,
    # Writes down what a part will show at a size, from smaller runs, before it is measured.
    [Parameter(ParameterSetName = "Predict", Mandatory = $true)][ValidateSet("worker", "group", "social")][string]$Predict,
    [Parameter(ParameterSetName = "Predict", Mandatory = $true)][int]$At,
    [Parameter(ParameterSetName = "Compare", Mandatory = $true)][switch]$Compare
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
[string[]]$arguments = switch ($PSCmdlet.ParameterSetName) {
    "Collect" { "collect"; (Resolve-Path -LiteralPath $Collect).Path }
    "Predict" { "predict"; $Predict; $At; $(if ($Predict -eq "social") { 2 } else { 1 }) }
    "Compare" { "compare" }
    default {
        "answer"; (Join-Path $root "artifacts\capacity\answer"); $PlayersPerShard; $PlayersPerGroup
        # "powershell -File" gives a list as one text.
        $Players -split ","
    }
}
Push-Location $root
try {
    dotnet run --project (Join-Path $root "tools\Benchmark") --configuration Release --verbosity quiet -- capacity @arguments
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
