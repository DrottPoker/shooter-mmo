# No network, Editor or database. Pin the conditions that allow reusing a CI result.
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot/Test-ReleaseImpact.ps1"
. (Join-Path $PSScriptRoot 'VerifiedMerge.ps1')
. (Join-Path $PSScriptRoot 'UnityCheck.ps1')
. (Join-Path $PSScriptRoot 'CheckWorkers.ps1')
. (Join-Path $PSScriptRoot 'Delivery.ps1')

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
        # The script answers 0 or 1. Any other code is a crash of the shell, not an answer, and runs once more.
        foreach ($attempt in 1, 2) {
            $output = & $shell -NoProfile -ExecutionPolicy Bypass -File $verify -ResultsDirectory $root -Projects 'A,B' 2>&1 | Out-String
            $exitCode = $LASTEXITCODE
            if ($exitCode -in 0, 1) { break }
            Write-Warning "The shell crashed with exit $exitCode in attempt ${attempt}:`n$output"
        }
    }
    finally { $ErrorActionPreference = $previous }
    Assert-Condition ($exitCode -eq $(if ($Pass) { 0 } else { 1 })) "Unexpected result verification exit ${exitCode}:`n$output"
}
try {
    # A new or ignored MSBuild input must still fail the policy, even outside a project directory.
    $fixture = Join-Path $root 'policy'
    $null = [IO.Directory]::CreateDirectory((Join-Path $fixture 'tools'))
    $null = [IO.Directory]::CreateDirectory((Join-Path $fixture 'src/Client/Packages'))
    Copy-Item "$PSScriptRoot/../Verify-DependencyPolicy.ps1" "$fixture/tools"
    $packages = "$PSScriptRoot/../../src/Client/Packages"
    $pin = (Get-Content "$packages/manifest.json" -Raw | ConvertFrom-Json).dependencies.'com.revenantx.litenetlib'
    $locked = (Get-Content "$packages/packages-lock.json" -Raw | ConvertFrom-Json).dependencies.'com.revenantx.litenetlib'
    $manifestPath = "$fixture/src/Client/Packages/manifest.json"
    $lockPath = "$fixture/src/Client/Packages/packages-lock.json"
    $manifestText = @{ dependencies = @{ 'com.revenantx.litenetlib' = $pin } } | ConvertTo-Json
    $lockText = @{ dependencies = @{ 'com.revenantx.litenetlib' = $locked } } | ConvertTo-Json -Depth 5
    [IO.File]::WriteAllText($manifestPath, $manifestText)
    [IO.File]::WriteAllText($lockPath, $lockText)
    $invalid = '<Project><ItemGroup><PackageReference Include="Sample" Version="*" /></ItemGroup></Project>'
    foreach ($directory in '.claude/worktrees/test', 'nested/bin', 'nested/obj') {
        $null = [IO.Directory]::CreateDirectory((Join-Path $fixture $directory))
        [IO.File]::WriteAllText("$fixture/$directory/ignored.props", $invalid)
    }
    git init --quiet $fixture
    if ($LASTEXITCODE) { throw 'Could not create the policy fixture.' }
    $null = & "$fixture/tools/Verify-DependencyPolicy.ps1"
    foreach ($case in @(
        @{ Path = $manifestPath; Text = $manifestText.Replace($pin, "0.0.1") },
        @{ Path = $lockPath; Text = $lockText.Replace(('"' + $locked.hash + '"'), ('"' + ('0' * 40) + '"')) },
        @{ Path = $lockPath; Text = $lockText.Replace('"git"', '"registry"') },
        @{ Path = "$fixture/other.csproj"; Text = '<Project><ItemGroup><PackageReference Include="LiteNetLib" Version="0.0.1" /></ItemGroup></Project>' }
    )) {
        [IO.File]::WriteAllText($case.Path, $case.Text)
        $refused = $false
        try { $null = & "$fixture/tools/Verify-DependencyPolicy.ps1" }
        catch { $refused = $_.Exception.Message -match "LiteNetLib" }
        Assert-Condition $refused "Did not reject an unreviewed LiteNetLib dependency in $($case.Path)."
        [IO.File]::WriteAllText($manifestPath, $manifestText)
        [IO.File]::WriteAllText($lockPath, $lockText)
    }
    Remove-Item -LiteralPath "$fixture/other.csproj"
    [IO.File]::WriteAllText("$fixture/.gitignore", '*.targets')
    foreach ($path in 'root.props', 'nested/untracked.csproj', 'nested/ignored.targets') {
        [IO.File]::WriteAllText("$fixture/$path", $invalid)
        $refused = $false
        try { $null = & "$fixture/tools/Verify-DependencyPolicy.ps1" }
        catch { $refused = $_.Exception.Message.Contains($path) }
        Assert-Condition $refused "Did not reject $path."
        Remove-Item -LiteralPath "$fixture/$path"
    }

    $commands = @(foreach ($code in 0, 1, 0) {
        @{ Program = $shell; Name = "case $code"; Arguments = @('-NoProfile', '-Command', "Write-Output $code; exit $code") }
    })
    foreach ($limit in 1, 3) {
        $ran = @(Invoke-CheckWorkers $commands $root $limit)
        Assert-Condition ($ran.Count -eq 3 -and ($ran.Passed -join ',') -eq 'True,False,True') "Worker statuses at $limit"
        Assert-Condition (($ran.Lines -join ',') -eq '0,1,0') 'Lost or reordered worker output.'
    }
    $missing = @(Invoke-CheckWorkers @(@{ Program = 'missing-check-xyz'; Name = 'missing'; Arguments = @() }) $root)
    Assert-Condition ($missing.Count -eq 1 -and $missing[0].Passed -eq $false) 'A missing tool must fail.'
    $log = Join-Path $root 'checks.log'
    [IO.File]::WriteAllLines($log, @('  Failed: Mmorpg.A.Test', '  Failed Mmorpg.B.Test(value: 2) [2 ms]', '  at Mmorpg.C.NotATest'))
    Assert-Condition (((Get-CheckFailures $log) -join ',') -eq 'Mmorpg.A.Test,Mmorpg.B.Test') 'Failed test identities.'
    & {
        function Invoke-GitHubJson {
            @{ jobs = @(@{ id = 1; name = 'CI'; created_at = '2026-01-01T10:00:00Z'; started_at = '2026-01-01T10:00:05Z'
                completed_at = '2026-01-01T10:01:05Z'; conclusion = 'success' }) }
        }
        $timings = @(Get-DeliveryJobs @(@{ detailsUrl = '/actions/runs/42/job/1' }, @{ detailsUrl = '/actions/runs/42/job/2' }))
        Assert-Condition ($timings.Count -eq 1 -and $timings[0].queueSeconds -eq 5 -and $timings[0].runSeconds -eq 60) 'CI durations.'
        Assert-Condition ($null -eq (Get-DeliverySeconds $null '2026-01-01')) 'Missing timestamps must stay unknown.'
    }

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
