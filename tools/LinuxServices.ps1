# Runs the services and the generator of tools/Test-Load.ps1 in Linux containers, from the same built
# files as on Windows. Dot-source it after LocalStackCommon.ps1 and ProcessorSets.ps1, because it
# replaces functions of both. docs/STACK_STRESS_TESTING.md describes it under -Linux.
#
# The containers share the network of Docker's virtual machine, so the addresses of the plan stay the
# same and no game packet passes Docker's bridge between Linux and Windows.

$LinuxImage = "shooter-mmo/game-service:local"
$LinuxPrefix = "shooter-mmo-stack-stress-linux-"
$LinuxRoot = "/repo"
$script:linuxProcessors = $null
${function:Start-WindowsProcess} = ${function:Start-StackProcess}

function Assert-LinuxReady {
    if ((Get-NativeLines "docker" @("image", "inspect", "--format", "{{.Id}}", $LinuxImage)).ExitCode -ne 0) {
        throw "-Linux needs the image $LinuxImage. Build it with: docker build -f deploy/Dockerfile --target game-service -t $LinuxImage ."
    }

    # Their ports are those of the virtual machine, so the check of the ports on Windows does not see them.
    $names = Get-LinuxContainers
    if ($names.Count -gt 0) {
        throw "Another run with -Linux has the containers $($names -join ', '). Wait for it, or remove what a run that was cut off left with: docker rm -f $($names -join ' ')"
    }
}

function Get-LinuxContainers {
    , @((Get-NativeLines "docker" @("ps", "-a", "--filter", "name=^$LinuxPrefix", "--format", "{{.Names}}")).Lines | Where-Object { $_ })
}

# What did not stop in time. Only for a run that started, because the names are the same in every run.
function Remove-LinuxContainers {
    $names = Get-LinuxContainers
    if ($names.Count -gt 0 -and (Get-NativeLines "docker" (@("rm", "-f") + $names)).ExitCode -ne 0) {
        throw "The containers $($names -join ', ') could not be removed."
    }
}

function ConvertTo-LinuxPath([string]$Value) {
    if ($Value.Contains($repositoryRoot)) { $Value.Replace($repositoryRoot, $LinuxRoot).Replace("\", "/") } else { $Value }
}

# The process is the Docker client. It lives as long as the container, gets its output and passes Ctrl+C on.
function Start-StackProcess([string]$Name, [string]$FilePath, [string[]]$ArgumentList, [hashtable]$Environment, [string]$LogRoot, [string]$WorkingDirectory) {
    $values = @{}
    foreach ($key in $Environment.Keys) {
        $values[$key] = ConvertTo-LinuxPath $Environment[$key]
        # The image has no Kerberos library, so the deployment turns this off too.
        if ($values[$key] -match "^Host=") { $values[$key] = $values[$key].TrimEnd(";") + ";GSS Encryption Mode=Disable" }
    }
    # Without a value, --env takes it from the client's environment, so no secret is on a command line.
    $names = @($values.Keys | ForEach-Object { "--env"; $_ })
    $processors = @(if ($script:linuxProcessors) { "--cpuset-cpus"; $script:linuxProcessors })
    # Only the generator reads the processes of the others.
    $processes = @(if ($Name -eq "generator") { "--pid"; "host" })
    $program = ConvertTo-LinuxPath ([IO.Path]::ChangeExtension($FilePath, ".dll"))
    $run = @("run", "--rm", "--name", "$LinuxPrefix$Name", "--network", "host", "--workdir", $LinuxRoot, "--entrypoint", "dotnet",
        "--volume", "${repositoryRoot}:${LinuxRoot}:ro", "--volume", "${LogRoot}:$(ConvertTo-LinuxPath $LogRoot)") +
        $processors + $processes + $names + @($LinuxImage, $program) + @($ArgumentList | ForEach-Object { ConvertTo-LinuxPath $_ })
    Start-WindowsProcess $Name "docker" $run $values $LogRoot $WorkingDirectory
}

# The id that the generator sees, with the processes of the whole virtual machine.
function Get-MeasuredProcessId([string]$Name, $Process) {
    $found = Get-NativeLines "docker" @("inspect", "--format", "{{.State.Pid}}", "$LinuxPrefix$Name")
    if ($found.ExitCode -ne 0) { throw "The container of $Name does not run." }
    [int]($found.Lines | Select-Object -First 1)
}

# The same numbers as on Windows, but the virtual machine does not say which of them are fast.
function Set-OwnProcessors([int[]]$Processors) {
    $script:linuxProcessors = $Processors -join ","
}

# Windows does not reach the network of the virtual machine, so a container of the stack's Redis image asks.
function Get-LinuxAnswer([string]$Url) {
    $answer = Get-NativeLines "docker" @("run", "--rm", "--network", "host", "--entrypoint", "wget", "redis:7-alpine", "-q", "-T", "2", "-O", "-", $Url)
    if ($answer.ExitCode -eq 0) { $answer.Lines -join "`n" }
}

function Test-HttpReady([string]$Url) {
    $null -ne (Get-LinuxAnswer $Url)
}

function Test-ShardOnline([string]$DirectoryUrl, [string]$ShardId) {
    $answer = Get-LinuxAnswer "$DirectoryUrl/api/shards"
    if (-not $answer) { return $false }
    $shards = $answer | ConvertFrom-Json
    @($shards | Where-Object { $_.id -eq $ShardId -and $_.isOnline }).Count -eq 1
}
