# Samples what other programs use before and during a measurement, for tools/Measure-ClientCrowd.ps1,
# tools/Test-ClientLoad.ps1, tools/Test-Load.ps1 and tools/Wait-QuietHost.ps1. ClientCrowdCommon.ps1
# reads the samples. Dot-source it.

# The ids of the processes that are part of the measurement by where they come from: the
# processes that the script or engine with the process id $RootProcessId started, directly or through
# another one (the services, the bots, the Unity Editor that builds and starts the test player,
# the player, and the load monitor), a test player below the project, and Docker's backend with
# what it started, such as the wsl.exe that carries the containers' network. With $EditorMeasures also
# this project's Unity Editor with its import workers, for a run that an open Editor starts the
# player of. Command lines are only compared, never printed: an Editor's holds an access token.
function Get-MeasurementProcessIds([string]$OwnProjectPath, [int]$RootProcessId, [bool]$EditorMeasures) {
    $ownPath = $OwnProjectPath.Replace('/', '\').TrimEnd('\')
    $all = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, CreationDate, Name, ExecutablePath)
    $byId = @{}
    foreach ($process in $all) {
        $byId[[int]$process.ProcessId] = $process
    }

    $children = @{}
    foreach ($process in $all) {
        # A parent that started after its child is another process that got the number of the
        # real parent, which has ended.
        $parent = $byId[[int]$process.ParentProcessId]
        if ($null -ne $parent -and $null -ne $parent.CreationDate -and $null -ne $process.CreationDate -and
            $parent.CreationDate -le $process.CreationDate -and $parent.ProcessId -ne $process.ProcessId) {
            $children[[int]$parent.ProcessId] = @($children[[int]$parent.ProcessId]) + [int]$process.ProcessId
        }
    }

    $owned = @{}
    $queue = [Collections.Generic.Queue[int]]::new()
    $queue.Enqueue($RootProcessId)
    foreach ($process in $all) {
        if ($process.Name -eq "com.docker.backend.exe") {
            $queue.Enqueue([int]$process.ProcessId)
        }
    }

    while ($queue.Count -gt 0) {
        $id = $queue.Dequeue()
        if ($owned.ContainsKey($id)) {
            continue
        }

        $owned[$id] = $true
        foreach ($child in @($children[$id])) {
            if ($null -ne $child) {
                $queue.Enqueue($child)
            }
        }
    }

    foreach ($process in $all) {
        if ($process.Name -eq "PlayerWithTests.exe" -and
            ([string]$process.ExecutablePath).StartsWith($ownPath + '\', [StringComparison]::OrdinalIgnoreCase)) {
            $owned[[int]$process.ProcessId] = $true
        }
    }

    # The Editor names the project with backslashes, its asset import workers with slashes.
    foreach ($unity in @(if ($EditorMeasures) { Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" })) {
        if (([string]$unity.CommandLine).Replace('/', '\').IndexOf($ownPath, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $owned[[int]$unity.ProcessId] = $true
        }
    }

    $owned
}

# What one sample of the machine's load says about everything that is not the measurement: the
# processor seconds of every other process since the last sample, and the 3D engine use of the
# graphics card by every other process, with the busiest of each. Part of the measurement are
# the processes of Get-MeasurementProcessIds and, by name, Docker with the containers, the
# desktop compositor that shows the player's window, and the system itself. Everything else is
# not, also when it has the name of a process of the measurement: another .NET program or
# PowerShell script, another Unity Editor, such as the CI runner's, a build, or a game.
function Get-ForeignLoadSample([string]$OwnProjectPath, [hashtable]$Previous, [int]$RootProcessId, [bool]$EditorMeasures) {
    $measurement = @("vmmem", "VmmemWSL", "com.docker.backend", "com.docker.build", "Docker Desktop",
        "dwm", "System", "Idle", "Registry", "Memory Compression", "csrss", "smss", "wininit",
        "services", "lsass", "WmiPrvSE", "audiodg")
    $owned = Get-MeasurementProcessIds $OwnProjectPath $RootProcessId $EditorMeasures
    $seconds = 0.0
    $byName = @{}
    $names = @{}
    foreach ($process in Get-Process) {
        $names[$process.Id] = $process.ProcessName
        if ($null -eq $process.TotalProcessorTime) {
            continue
        }

        $cpu = $process.TotalProcessorTime.TotalSeconds
        $key = [string]$process.Id
        $delta = if ($Previous.ContainsKey($key)) { [Math]::Max(0.0, $cpu - $Previous[$key]) } else { 0.0 }
        $Previous[$key] = $cpu
        $own = $owned.ContainsKey($process.Id) -or ($measurement -contains $process.ProcessName)
        if (-not $own -and $delta -gt 0) {
            $seconds += $delta
            $byName[$process.ProcessName] = [double]$byName[$process.ProcessName] + $delta
        }
    }

    # Without an answer of the counters the use of the graphics card is unknown, not zero. An
    # engine that ended between the listing and the reading only costs its own value.
    $gpu = $null
    $gpuByName = @{}
    $counters = Get-Counter '\GPU Engine(*engtype_3D)\Utilization Percentage' -ErrorAction SilentlyContinue
    if ($counters -and @($counters.CounterSamples).Count -gt 0) {
        $gpu = 0.0
        foreach ($counter in $counters.CounterSamples) {
            if ($counter.InstanceName -notmatch 'pid_(\d+)_') {
                continue
            }

            $processId = [int]$Matches[1]
            $name = [string]$names[$processId]
            if ($owned.ContainsKey($processId) -or $name -eq "dwm") {
                continue
            }

            $gpu += $counter.CookedValue
            $gpuByName[$name] = [double]$gpuByName[$name] + $counter.CookedValue
        }
    }

    [pscustomobject]@{
        Seconds = $seconds
        Names = @($byName.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 3 | ForEach-Object { $_.Key })
        GpuPercent = $gpu
        GpuNames = @($gpuByName.GetEnumerator() | Where-Object { $_.Value -ge 1 } | Sort-Object Value -Descending | Select-Object -First 3 | ForEach-Object { $_.Key })
    }
}

# Waits until other programs stay below both limits for some samples in a row, one about every
# three seconds. Once one was above, it takes fifteen, so that a program that pauses does not pass.
# A sample that cannot be read is not quiet. Throws when the time is up.
function Wait-QuietMachine([string]$OwnProjectPath, [int]$RootProcessId, [double]$Processors, [double]$GpuPercent, [int]$TimeoutMinutes, [int]$Samples = 15, [bool]$EditorMeasures) {
    $previous = @{}
    $last = $null
    $quiet = 0
    $busy = 0
    $deadline = (Get-Date).AddMinutes($TimeoutMinutes)
    while ($quiet -lt $(if ($busy) { 15 } else { $Samples })) {
        $reason = $null
        $first = $null -eq $last
        try {
            $sample = Get-ForeignLoadSample $OwnProjectPath $previous $RootProcessId $EditorMeasures
            $now = Get-Date
            $used = if ($first) { 0.0 } else { $sample.Seconds / [Math]::Max(0.5, ($now - $last).TotalSeconds) }
            $last = $now
            $use = "other processes use {0:N1} processors ({1})" -f $used, ($sample.Names -join ", ")
            if ($null -eq $sample.GpuPercent) {
                $reason = "the use of the graphics card cannot be read from the counter 'GPU Engine'; $use"
            }
            elseif ($used -gt $Processors -or $sample.GpuPercent -gt $GpuPercent) {
                $reason = "{0} and {1:N0} % of the graphics card ({2})" -f $use, $sample.GpuPercent, ($sample.GpuNames -join ", ")
            }
        }
        catch {
            $reason = "what other processes use cannot be read ($($_.Exception.Message))"
        }

        if ($reason) {
            # One line when the wait starts and one about every minute after.
            if ($busy % 25 -eq 0) {
                Write-Step "Waiting: $reason."
            }
            $busy++
            $quiet = 0
        }
        elseif (-not $first) {
            # The first sample only starts the count of processor time.
            $quiet++
        }

        if ((Get-Date) -gt $deadline) {
            throw "Other programs kept the processor or the graphics card busy for $TimeoutMinutes minutes, or their use could not be read."
        }
        Start-Sleep -Seconds 2
    }
}

# Samples the load of other processes, the whole processor, and the test player's memory into a
# file about every two seconds while a run lasts.
function Start-LoadMonitor([string]$Path, [string]$ProjectPath, [int]$RootProcessId = $PID, [bool]$EditorMeasures) {
    $definitions = "function Get-MeasurementProcessIds { ${function:Get-MeasurementProcessIds} }`nfunction Get-ForeignLoadSample { ${function:Get-ForeignLoadSample} }"
    Start-Job -ArgumentList $ProjectPath, $Path, $definitions, $RootProcessId, $EditorMeasures -ScriptBlock {
        param($OwnProjectPath, $OutputPath, $Definitions, $RootProcessId, $EditorMeasures)
        . ([scriptblock]::Create($Definitions))
        # The invariant culture, so no decimal comma splits a column.
        $invariant = [Globalization.CultureInfo]::InvariantCulture
        $previous = @{}
        $null = Get-ForeignLoadSample $OwnProjectPath $previous $RootProcessId $EditorMeasures
        $last = [DateTime]::UtcNow
        "utc,foreignProcessors,foreignGpuPercent,processorPercent,playerPrivateMegabytes,playerWorkingSetMegabytes,foreign,playerDedicatedGpuMiB" | Set-Content -LiteralPath $OutputPath
        while ($true) {
            Start-Sleep -Seconds 2
            $sample = Get-ForeignLoadSample $OwnProjectPath $previous $RootProcessId $EditorMeasures
            $now = [DateTime]::UtcNow
            $processors = $sample.Seconds / [Math]::Max(0.5, ($now - $last).TotalSeconds)
            $last = $now
            $processor = (Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'").PercentProcessorTime
            $player = Get-Process -Name "PlayerWithTests", "MMORPG" -ErrorAction SilentlyContinue |
                Where-Object { $_.Path -and $_.Path.StartsWith($OwnProjectPath + '\', [StringComparison]::OrdinalIgnoreCase) } |
                Select-Object -First 1
            $private = if ($player) { ($player.PrivateMemorySize64 / 1MB).ToString("F0", $invariant) } else { "" }
            $working = if ($player) { ($player.WorkingSet64 / 1MB).ToString("F0", $invariant) } else { "" }
            $dedicated = ""
            if ($player) {
                $adapters = @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -Filter "Name LIKE 'pid_$($player.Id)_%'" -ErrorAction SilentlyContinue |
                    Where-Object { $_.Name -like "pid_$($player.Id)_*" -and $null -ne $_.DedicatedUsage })
                if ($adapters.Count -gt 0) {
                    $dedicated = (($adapters | Measure-Object DedicatedUsage -Sum).Sum / 1MB).ToString("F1", $invariant)
                }
            }
            $foreign = @($sample.Names) + @($sample.GpuNames | ForEach-Object { "gpu:" + $_ })
            [string]::Format($invariant, "{0:o},{1:F2},{2:F1},{3},{4},{5},{6},{7}", $now, $processors, $sample.GpuPercent, $processor, $private, $working, ($foreign -join " "), $dedicated) |
                Add-Content -LiteralPath $OutputPath
        }
    }
}

# Stops the load monitor and says why it had stopped by itself, or nothing when it still ran.
function Stop-LoadMonitor($Job) {
    $failure = $null
    if ($Job.State -ne "Running") {
        $child = $Job.ChildJobs[0]
        $reasons = @(@($child.JobStateInfo.Reason) + @($child.Error) | Where-Object { $null -ne $_ } | ForEach-Object { "$_" })
        $failure = "The load monitor had stopped ($($Job.State))" + $(if ($reasons.Count -gt 0) { ": " + $reasons[0] } else { "." })
    }

    Stop-Job $Job
    Remove-Job $Job -Force
    $failure
}

# A cleanup step of a benchmark run, whatever it showed: writes background.json with what other
# programs used between the two times and stops the monitor. Without a time it covers everything
# since the monitor started or until now. Without the file the engine measures again.
function Complete-LoadMonitor($Job, [string]$RunFolder, $From, $To) {
    try {
        Save-BackgroundLoad $RunFolder $(if ($From) { $From } else { $Job.PSBeginTime }) $(if ($To) { $To } else { [DateTime]::UtcNow })
    }
    catch {
        Write-Step "WARNING: what other programs used could not be saved. $($_.Exception.Message)"
    }
    finally {
        $failure = Stop-LoadMonitor $Job
        if ($failure) {
            Write-Step "WARNING: $failure"
        }
    }
}
