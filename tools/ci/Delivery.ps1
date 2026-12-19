# Local observations survive deletion of the task worktree. Never store command output.
function Get-DeliveryDirectory {
    $first = @(git -c core.quotepath=off worktree list --porcelain)[0]
    if ($LASTEXITCODE -ne 0 -or $first -notmatch '^worktree (.+)$') { throw 'Cannot find the main checkout.' }
    Join-Path $Matches[1] 'TestResults/Delivery'
}

function Write-DeliveryEvent([string]$Kind, $Data, [string]$Branch, [string]$Head) {
    try {
        if (-not $Branch) { $Branch = git branch --show-current }
        if (-not $Head) { $Head = git rev-parse HEAD }
        $folder = [IO.Directory]::CreateDirectory((Get-DeliveryDirectory))
        $eventData = [ordered]@{
            schema = 1
            utc = [DateTime]::UtcNow.ToString('o')
            kind = $Kind
            branch = $Branch
            head = $Head
            data = $Data
        }
        $file = Join-Path $folder.FullName "$([guid]::NewGuid()).json"
        [IO.File]::WriteAllText($file, ($eventData | ConvertTo-Json -Depth 8))
    }
    catch { Write-Warning "Could not record delivery timing for $Kind." }
}

function Get-DeliverySeconds($From, $To) {
    if ($From -and $To) {
        $duration = ([DateTimeOffset]$To - [DateTimeOffset]$From).TotalSeconds
        if ($duration -ge 0) { return [Math]::Round($duration, 3) }
    }
    return $null
}

function Get-DeliveryJobs($Rollup) {
    # GitHub reports the time each job was queued separately from the workflow start.
    $runs = @($Rollup | ForEach-Object {
        if ($_.detailsUrl -match '/actions/runs/([0-9]+)/job/') { $Matches[1] }
    } | Sort-Object -Unique)
    foreach ($run in $runs) {
        $page = Invoke-GitHubJson -ArgumentList @('api', "repos/{owner}/{repo}/actions/runs/$run/jobs?per_page=100")
        foreach ($job in $page.jobs) {
            [pscustomobject]@{
                id = $job.id
                name = $job.name
                result = $job.conclusion
                queueSeconds = Get-DeliverySeconds $job.created_at $job.started_at
                runSeconds = Get-DeliverySeconds $job.started_at $job.completed_at
            }
        }
    }
}

function Get-CheckFailures([string]$Log) {
    $failed = [Collections.Generic.HashSet[string]]::new()
    foreach ($line in [IO.File]::ReadLines($Log)) {
        # Only record method names. Test parameters and assertion messages may contain private data.
        if ($line -match '^\s*(?:Failed:?\s+)?(Mmorpg\.[\w.+]+)(?:\(.*\))?(?:\s+\[.+\]|: Failed)?\s*$') {
            if ($line -match '^\s*Failed|: Failed\s*$') {
                $null = $failed.Add([regex]::Match($line, 'Mmorpg\.[\w.+]+').Value)
            }
        }
    }
    $failed | Sort-Object
}
