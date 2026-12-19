# Independent commands share no output files. Drain every worker, including on failure.
function Invoke-CheckWorkers($Commands, [string]$Root, [int]$Limit = 3) {
    $pool = [RunspaceFactory]::CreateRunspacePool(1, $Limit)
    $pending = [Collections.Generic.List[object]]::new()
    $worker = {
        param($Command, $Directory)
        $ErrorActionPreference = 'Stop'
        Set-Location -LiteralPath $Directory
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $arguments = $Command.Arguments
        $LASTEXITCODE = $null
        $ErrorActionPreference = 'Continue'
        $lines = @(& $Command.Program @arguments 2>&1 | ForEach-Object { "$_" })
        [pscustomobject]@{
            Name = $Command.Name
            Passed = $LASTEXITCODE -eq 0
            Seconds = $timer.Elapsed.TotalSeconds
            Lines = $lines
        }
    }
    try {
        $pool.Open()
        foreach ($command in $Commands) {
            $pipeline = [PowerShell]::Create()
            $entry = @{ Pipeline = $pipeline; Name = $command.Name; Handle = $null }
            $pending.Add($entry)
            $pipeline.RunspacePool = $pool
            $null = $pipeline.AddScript($worker.ToString()).AddArgument($command).AddArgument($Root)
            $entry.Handle = $pipeline.BeginInvoke()
        }
        foreach ($entry in $pending) {
            try {
                $output = $entry.Pipeline.EndInvoke($entry.Handle)
                if ($output.Count -ne 1 -or $output[0].Name -ne $entry.Name) {
                    throw "Missing worker result for $($entry.Name)."
                }
                $output[0]
            }
            catch {
                [pscustomobject]@{ Name = $entry.Name; Passed = $false; Seconds = 0; Lines = @($_.Exception.Message) }
            }
        }
    }
    finally {
        foreach ($entry in $pending) {
            if ($entry.Handle) { $null = $entry.Handle.AsyncWaitHandle.WaitOne() }
            $entry.Pipeline.Dispose()
        }
        $pool.Dispose()
    }
}
