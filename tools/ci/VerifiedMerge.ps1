# Only an ordinary merge onto the exact previous development tip can reuse a PR.
# Both the PR checkout and the push derive this key from the actual commit.
function Get-MergeIdentity([string]$Revision) {
    if ($Revision -cnotmatch '^([a-f0-9]{40}) ([a-f0-9]{40}) ([a-f0-9]{40})$') { return }
    $tree, $base, $head = $Revision.Split(' ')
    $hash = [Security.Cryptography.SHA256]::Create()
    try {
        $digest = $hash.ComputeHash([Text.Encoding]::ASCII.GetBytes($Revision))
        [pscustomobject]@{
            Base = $base
            Head = $head
            Key = [BitConverter]::ToString($digest).Replace('-', '').ToLowerInvariant()
        }
    }
    finally { $hash.Dispose() }
}

function Test-VerifiedJobs($Run, $Report, $Identity, [string]$Repository) {
    if ($Run.event -cne 'pull_request' -or $Run.status -cne 'completed' -or
        $Run.conclusion -cne 'success' -or $Run.head_sha -cne $Identity.Head -or
        $Run.path -cne '.github/workflows/ci.yml' -or $Run.head_repository.full_name -cne $Repository -or
        $Run.repository.full_name -cne $Repository -or $Run.run_attempt -ne 1) { return $false }

    $expected = @(
        'Changed files',
        'Backend checks and unit tests', 'Integration tests (items)', 'Integration tests (other)',
        'Observability configuration', 'Server images', 'Unity quality gate'
    )
    $jobs = @($Report.jobs)
    if ($Report.total_count -ne $expected.Count -or $jobs.Count -ne $expected.Count) { return $false }
    foreach ($name in $expected) {
        $matching = @($jobs | Where-Object { $_.name -ceq $name })
        if ($matching.Count -ne 1) { return $false }
        $job = $matching[0]
        if ($job.status -cne 'completed' -or $job.conclusion -cne 'success' -or
            $job.run_id -ne $Run.id -or $job.run_attempt -ne 1) { return $false }
        if ($name -eq 'Backend checks and unit tests') {
            $proof = @($job.steps | Where-Object { $_.name -ceq "Verified $($Identity.Key)" })
            if ($proof.Count -ne 1 -or $proof[0].conclusion -cne 'success') { return $false }
        }
    }
    return $true
}

function Find-VerifiedMerge($Identity, [string]$Before) {
    if ($env:GITHUB_EVENT_NAME -cne 'push' -or $env:GITHUB_REF -cne 'refs/heads/development' -or
        -not $Identity -or $Before -cne $Identity.Base) { return $false }

    # Read only this repository's CI runs. A missing record, API error, rerun,
    # skipped job or different tree or parent requires a fresh run.
    try {
        $repo = $env:GITHUB_REPOSITORY
        $api = "$env:GITHUB_API_URL/repos/$repo/actions"
        $headers = @{ Authorization = "Bearer $env:GH_TOKEN" }
        $url = "$api/workflows/ci.yml/runs?event=pull_request&status=success&head_sha=$($Identity.Head)&per_page=5"
        $runs = Invoke-RestMethod -Uri $url -Headers $headers -TimeoutSec 10 -ErrorAction Stop
        foreach ($run in $runs.workflow_runs) {
            if ("$($run.id)" -notmatch '^[1-9][0-9]+$') { continue }
            $url = "$api/runs/$($run.id)/jobs?per_page=100"
            $report = Invoke-RestMethod -Uri $url -Headers $headers -TimeoutSec 10 -ErrorAction Stop
            if (Test-VerifiedJobs $run $report $Identity $repo) {
                Write-Host "Identical tree and parents passed every CI job in PR run $($run.id)."
                return $true
            }
        }
    }
    catch { Write-Host "Could not verify an earlier pull request run. Running all checks." }
    return $false
}
