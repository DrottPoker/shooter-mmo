# Inspect local observations by PR or branch, including the individual check and CI job times.
param([string]$Branch, [int]$Number, [switch]$Json)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/ci/Delivery.ps1"
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $root = Get-DeliveryDirectory
    if (!(Test-Path -LiteralPath $root)) { throw 'No local delivery events yet.' }
    $events = @(Get-ChildItem -LiteralPath $root -Filter '*.json' | ForEach-Object {
        Get-Content -Raw -Encoding UTF8 -LiteralPath $_.FullName | ConvertFrom-Json
    } | Sort-Object utc)
    if ($Number) {
        $matchesByNumber = @($events | Where-Object { $_.data.number -eq $Number })
        if (!$matchesByNumber.Count) { throw "No observations for PR $Number." }
        $Branch = $matchesByNumber[-1].branch
    }
    if (!$Branch) { $Branch = git branch --show-current }
    $events = @($events | Where-Object { $_.branch -ceq $Branch })
    if ($Number) {
        $events = @($events | Where-Object { $_.utc -le $matchesByNumber[-1].utc })
    }
    $start = @($events | Where-Object kind -eq start)
    if ($start.Count) { $events = @($events | Where-Object { $_.utc -ge $start[-1].utc }) }
    if (!$events.Count) { throw "No observations for $Branch." }
    $checks = @($events | Where-Object kind -eq checks)
    $pushes = @($events | Where-Object kind -eq push)
    $waits = @($events | Where-Object kind -eq wait)
    $merged = @($events | Where-Object kind -eq merge)
    $jobs = @($waits | ForEach-Object { $_.data.jobs } | Where-Object { $_ } | Group-Object id | ForEach-Object { $_.Group[-1] })
    $summary = [ordered]@{
        branch = $Branch
        pushes = $pushes.Count
        checks = $checks.Count
        localSeconds = ($checks | ForEach-Object { $_.data.seconds } | Measure-Object -Sum).Sum
        waitSeconds = ($waits | ForEach-Object { $_.data.seconds } | Measure-Object -Sum).Sum
        reviewPendingSeconds = ($waits | ForEach-Object { $_.data.reviewPendingSeconds } | Measure-Object -Sum).Sum
        commitToMergeSeconds = Get-DeliverySeconds $pushes[0].data.firstCommitAt $merged[0].data.mergedAt
        failedTests = @($checks | ForEach-Object { $_.data.failures } | Where-Object { $_ } | Group-Object | Select-Object Name, Count)
        jobs = $jobs
    }
    if ($Json) {
        [ordered]@{ summary = $summary; events = $events } | ConvertTo-Json -Depth 10
    }
    else {
        [pscustomobject]$summary | Format-List -Property * -ExcludeProperty jobs
        $jobs | Format-Table -AutoSize
        foreach ($check in $checks) {
            Write-Host "$($check.utc) - $($check.data.seconds) s, $($check.data.logBytes) bytes"
            $check.data.checks | Format-Table Name, Passed, Seconds
        }
    }
}
finally { Pop-Location }
