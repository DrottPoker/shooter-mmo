# Inspect the whole branch. Push only the exact, clean commit that was reviewed.
param([string]$ReviewedCommit)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/PullRequestCommon.ps1"
. "$PSScriptRoot/ci/Delivery.ps1"
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $branch = Invoke-Git branch --show-current
    if (-not $branch -or $branch -in 'main', 'development', 'master') { throw 'Expected a task branch.' }
    $head = Invoke-Git rev-parse HEAD
    $base = Invoke-Git merge-base origin/development HEAD
    if ($head -eq $base) { throw 'Commit the task before review.' }
    if (@(Invoke-Git status --porcelain).Count) { throw 'Review a clean checkout. Preserve unrelated edits in their original checkout.' }
    if (-not (Test-Git diff --check $base HEAD)) { throw 'Resolve the whitespace or conflict markers.' }
    if (-not $ReviewedCommit) {
        Invoke-Git diff --stat $base HEAD
        & "$PSScriptRoot/Show-ReleaseImpact.ps1" -Base $base -Head $head
        Write-Host "Review git diff $base $head"
        Write-Host 'Check intent, trust boundaries, server authority, protocol compatibility and client rollout.'
        Write-Host 'Check scale, allocations, concurrency, storage, migrations and error paths.'
        Write-Host 'Check tests, visual evidence, documentation, secrets, unrelated edits and remaining debt.'
        Write-Host "After reading and approving the diff run ./tools/Review-Changes.ps1 -ReviewedCommit $head"
        return
    }
    if ($ReviewedCommit -cne $head) { throw 'HEAD changed. Review the new diff.' }
    $first = @(Invoke-Git log --reverse --first-parent --format=%cI "$base..HEAD")[0]
    & "$PSScriptRoot/Test-Changes.ps1" -Compact
    if ($LASTEXITCODE -ne 0) { throw 'The pre-push checks failed.' }
    if ((Invoke-Git rev-parse HEAD) -cne $head -or (Invoke-Git branch --show-current) -cne $branch -or
        @(Invoke-Git status --porcelain).Count -or (Invoke-Git merge-base origin/development HEAD) -cne $base) {
        throw 'Checkout changed during checks. Inspect the changes before pushing.'
    }
    Invoke-Git push origin "${head}:refs/heads/$branch"
    Invoke-Git branch "--set-upstream-to=origin/$branch" $branch
    Write-DeliveryEvent push @{ firstCommitAt = $first } $branch $head
}
finally { Pop-Location }
