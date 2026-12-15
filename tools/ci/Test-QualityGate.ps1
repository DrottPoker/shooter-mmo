# No network, Editor or database. Pin the conditions that allow reusing a CI result.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'VerifiedMerge.ps1')
. (Join-Path $PSScriptRoot 'UnityCheck.ps1')

function Assert-Condition([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

$tree = 'a' * 40
$base = 'b' * 40
$head = 'c' * 40
$identity = Get-MergeIdentity "$tree $base $head"
foreach ($invalid in @('', $tree, "$tree $base", "$tree $base $head $base")) {
    Assert-Condition ($null -eq (Get-MergeIdentity $invalid)) 'Accepted a non-merge.'
}
$repo = 'example/game'
$run = @{
    id = 42; event = 'pull_request'; status = 'completed'; conclusion = 'success'
    head_sha = $head; path = '.github/workflows/ci.yml'; run_attempt = 1
    head_repository = @{ full_name = $repo }; repository = @{ full_name = $repo }
}
$proof = @{ name = "Verified $($identity.Key)"; conclusion = 'success' }
$jobs = @(foreach ($name in @(
    'Backend checks and unit tests', 'Integration tests (items)', 'Integration tests (other)',
    'Changed files', 'Server images', 'Unity quality gate', 'Observability configuration'
)) {
    @{ name = $name; status = 'completed'; conclusion = 'success'; run_id = 42; run_attempt = 1 }
})
$jobs[0].steps = @($proof)
$report = @{ total_count = $jobs.Count; jobs = $jobs }
Assert-Condition (Test-VerifiedJobs $run $report $identity $repo) 'A complete, matching PR did not qualify.'
foreach ($revision in @("$base $base $head", "$tree $tree $head", "$tree $base $tree", "$tree $head $base")) {
    $different = Get-MergeIdentity $revision
    Assert-Condition (-not (Test-VerifiedJobs $run $report $different $repo)) 'Accepted different tree or parents.'
}
foreach ($job in $jobs) {
    foreach ($state in 'failure', 'skipped', 'cancelled', 'timed_out', '') {
        $job.conclusion = $state
        Assert-Condition (-not (Test-VerifiedJobs $run $report $identity $repo)) "Accepted $state on $($job.name)."
    }
    $job.conclusion = 'success'
}
foreach ($change in @(
    @{ event = 'push' }, @{ conclusion = 'failure' }, @{ status = 'in_progress' },
    @{ head_sha = $base }, @{ path = 'other.yml' }, @{ run_attempt = 2 },
    @{ head_repository = @{ full_name = 'fork/game' } }
)) {
    $other = $run.Clone()
    foreach ($key in $change.Keys) { $other[$key] = $change[$key] }
    Assert-Condition (-not (Test-VerifiedJobs $other $report $identity $repo)) 'Accepted a different or incomplete run.'
}
$partial = @{ total_count = $jobs.Count; jobs = $jobs[0..5] }
Assert-Condition (-not (Test-VerifiedJobs $run $partial $identity $repo)) 'Accepted an incomplete page.'
$jobs[0].steps = @()
Assert-Condition (-not (Test-VerifiedJobs $run $report $identity $repo)) 'Accepted missing proof.'

# Restrict the lookup itself as well as the response. Shadow HTTP only in this scope.
& {
    $previousEvent = $env:GITHUB_EVENT_NAME
    $previousRef = $env:GITHUB_REF
    $previousRepo = $env:GITHUB_REPOSITORY
    function Invoke-RestMethod {
        param($Uri)
        if ($offline) { throw 'Simulated lookup failure.' }
        if ($Uri -like '*/jobs?*') { return $report }
        return @{ workflow_runs = @($run) }
    }
    try {
        $jobs[0].steps = @($proof)
        $env:GITHUB_REPOSITORY = $repo
        $env:GITHUB_EVENT_NAME = 'push'
        $env:GITHUB_REF = 'refs/heads/development'
        $offline = $true
        Assert-Condition (-not (Find-VerifiedMerge $identity $base)) 'Accepted missing API evidence.'
        $offline = $false
        Assert-Condition (Find-VerifiedMerge $identity $base) 'Could not reuse a matching development merge.'
        Assert-Condition (-not (Find-VerifiedMerge $identity $head)) 'Accepted a different previous tip.'
        $env:GITHUB_EVENT_NAME = 'pull_request'
        Assert-Condition (-not (Find-VerifiedMerge $identity $base)) 'Reused checks on a PR.'
        $env:GITHUB_EVENT_NAME = 'push'
        $env:GITHUB_REF = 'refs/heads/main'
        Assert-Condition (-not (Find-VerifiedMerge $identity $base)) 'Reused checks on main.'
    }
    finally {
        $env:GITHUB_EVENT_NAME = $previousEvent
        $env:GITHUB_REF = $previousRef
        $env:GITHUB_REPOSITORY = $previousRepo
    }
}

# Run real child processes, including the normal Editor-to-headless fallback.
$root = Join-Path ([IO.Path]::GetTempPath()) "check-tests-$([guid]::NewGuid().ToString('N'))"
$null = [IO.Directory]::CreateDirectory($root)
$shell = (Get-Process -Id $PID).Path
$verify = Join-Path $PSScriptRoot '../Verify-TestResults.ps1'
function Assert-Results([bool]$Pass) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $null = & $shell -NoProfile -ExecutionPolicy Bypass -File $verify -ResultsDirectory $root -Projects 'A,B' 2>&1
        $exitCode = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previous }
    Assert-Condition (($exitCode -eq 0) -eq $Pass) "Unexpected result verification exit $exitCode."
}
try {
    $passed = '<TestRun><Results><UnitTestResult testName="sample" outcome="Passed" /></Results></TestRun>'
    foreach ($project in 'A', 'B', 'Unselected') {
        $null = [IO.Directory]::CreateDirectory((Join-Path $root $project))
    }
    [IO.File]::WriteAllText((Join-Path $root 'A/test-results.trx'), $passed)
    [IO.File]::WriteAllText((Join-Path $root 'Unselected/test-results.trx'), 'unreadable')
    Assert-Results $false
    foreach ($outcome in 'Failed', 'NotExecuted', 'Passed') {
        [IO.File]::WriteAllText((Join-Path $root 'B/test-results.trx'), $passed.Replace('Passed', $outcome))
        Assert-Results ($outcome -eq 'Passed')
    }
    [IO.File]::WriteAllText((Join-Path $root 'B/test-results.trx'), '<TestRun><Results /></TestRun>')
    Assert-Results $false

    foreach ($case in @(@(0, 1, $true), @(1, 0, $false), @(3, 0, $true), @(3, 1, $false))) {
        [IO.File]::WriteAllText((Join-Path $root 'Run-UnityEditorTests.ps1'), "exit $($case[0])")
        [IO.File]::WriteAllText((Join-Path $root 'Run-UnityTests.ps1'), "exit $($case[1])")
        $job = Start-UnityCheck $root
        try {
            $ok = Receive-UnityCheck $job
            Assert-Condition ($ok -eq $case[2]) "Unexpected Unity result for $case."
        }
        finally { Close-UnityCheck $job }
        Assert-Condition ($null -eq (Get-Job -Id $job.Id -ErrorAction SilentlyContinue)) 'Left a test job running.'
    }
}
finally { Remove-Item -LiteralPath $root -Recurse -Force }
Write-Host 'Quality gate helper checks passed.'
# The final negative child test left a nonzero native exit code in the calling shell.
exit 0
