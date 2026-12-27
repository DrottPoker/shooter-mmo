# The steps that tools/Test-Load.ps1, tools/Test-ClientLoad.ps1 and tools/Measure-ClientCrowd.ps1 share.
# Dot-source it after LocalStackCommon.ps1. Invoke-Captured uses $repositoryRoot and Save-ContainerLog
# $composeFile of the calling script.

# Runs a program and returns its exit code, standard output, and standard error.
function Invoke-Captured([string]$FilePath, [string[]]$ArgumentList) {
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = $FilePath
    $info.Arguments = ($ArgumentList | ForEach-Object { '"' + ($_ -replace '"', '\"') + '"' }) -join " "
    $info.WorkingDirectory = $repositoryRoot
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($info)
    $errorTask = $process.StandardError.ReadToEndAsync()
    $output = $process.StandardOutput.ReadToEnd()
    $process.WaitForExit()
    [pscustomobject]@{ ExitCode = $process.ExitCode; Output = $output; Error = $errorTask.Result }
}

function ConvertTo-Hashtable($Object) {
    $table = @{}
    if ($null -ne $Object) {
        foreach ($property in $Object.PSObject.Properties) {
            $table[$property.Name] = [string]$property.Value
        }
    }

    $table
}

function Assert-PortsFree([int[]]$TcpPorts, [int[]]$UdpPorts) {
    foreach ($port in $TcpPorts) {
        $listener = Get-TcpListener $port
        if ($listener) {
            throw "Process $($listener.OwningProcess) already listens on TCP port $port, which the load run needs. Stop it, then run the scenario again."
        }
    }

    foreach ($port in $UdpPorts) {
        $listener = Get-UdpListener $port
        if ($listener) {
            throw "Process $($listener.OwningProcess) already uses UDP port $port, which the load run needs. Stop the SimulationWorker that runs, then run the scenario again."
        }
    }
}

# Writes a container's log into the run folder before the container goes, with standard error,
# where PostgreSQL logs, in the same file.
function Save-ContainerLog([string]$Service, [string]$LogPath, [string[]]$Files = @($composeFile)) {
    if ((Invoke-StackCompose "logs --no-color --no-log-prefix $Service" $LogPath $Files 60) -ne 0) {
        Write-Step "The log of the $Service container could not be saved."
    }
}

function Remove-StackContainers([string]$LogPath, [string[]]$Files = @($composeFile)) {
    if ((Invoke-StackCompose "down --remove-orphans" $LogPath $Files 120) -ne 0) {
        throw "The disposable stack could not be removed. See $(Split-Path -Leaf $LogPath)."
    }
}

# Runs docker compose with both outputs in one log and returns its exit code. It throws when Docker
# does not answer in time.
function Invoke-StackCompose([string]$Arguments, [string]$LogPath, [string[]]$Files, [int]$Seconds) {
    $fileArguments = ($Files | ForEach-Object { '-f "' + $_ + '"' }) -join " "
    $command = "docker compose $fileArguments $Arguments > ""$LogPath"" 2>&1"
    $process = Start-Process -FilePath "cmd.exe" -ArgumentList "/d", "/c", $command -WindowStyle Hidden -PassThru
    Wait-Bounded $process "docker compose $Arguments" $Seconds
}

# Gives an offline character the sword of the client route. The development command prints a character
# list, which stays out of the evidence.
function Grant-RouteSword([string]$GameServiceExe, [string]$CharacterId, [hashtable]$Environment, [string]$WorkingDirectory) {
    $id = [Guid]::ParseExact($CharacterId, "D")
    $info = [Diagnostics.ProcessStartInfo]::new($GameServiceExe, "--dev-items-grant $id weapon.iron_sword 1 permanent")
    $info.WorkingDirectory = $WorkingDirectory
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($key in $Environment.Keys) { $info.EnvironmentVariables[$key] = $Environment[$key] }
    $info.EnvironmentVariables["ASPNETCORE_ENVIRONMENT"] = "Development"
    $grant = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $grant.StandardOutput.BaseStream.CopyToAsync([IO.Stream]::Null)
        $stderr = $grant.StandardError.BaseStream.CopyToAsync([IO.Stream]::Null)
        if (-not $grant.WaitForExit(60000)) { throw "Equipment grant timed out." }
        $stdout.Wait()
        $stderr.Wait()
        if ($grant.ExitCode -ne 0) { throw "Equipment grant failed." }
    }
    finally {
        if (-not $grant.HasExited) { $grant.Kill(); $null = $grant.WaitForExit(10000) }
        $grant.Dispose()
    }
}
