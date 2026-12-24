# Shared helpers of the production-like stack scripts, tools/New-DeploySecrets.ps1,
# tools/Start-DeployStack.ps1, tools/Stop-DeployStack.ps1, and tools/Test-DeployStack.ps1. They
# work in Windows PowerShell 5.1 and in PowerShell 7. Dot-source it from the script that needs it.
#
# Every Docker call of the stack names its Compose project and its Compose files, so nothing
# can reach a container, an image, a network, or a volume that is not this stack's.

$script:DeployRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$script:DeployProject = "shooter-mmo-deploy"
$script:DeployComposeFile = Join-Path $script:DeployRoot "deploy/docker-compose.production-like.yml"
$script:DeployTelemetryFile = Join-Path $script:DeployRoot "deploy/docker-compose.telemetry.yml"
$script:DeployEnvFile = Join-Path $script:DeployRoot "deploy/stack.env"
$script:DeployPostgresVolume = "$($script:DeployProject)_postgres_data"

# The services that run until they are stopped, and the setup jobs they depend on.
$script:DeployLongRunningServices = @("postgres", "redis", "directory-service", "directory-service-2", "game-service", "game-service-2", "social-service", "simulation-worker", "proxy")
$script:DeploySetupJobs = @("directory-init", "directory-migrate", "migrate", "social-init")

function Write-DeployStep([string]$Message) {
    Write-Host "[deploy] $Message"
}

function Test-DeployDocker {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & docker compose version *> $null
        $LASTEXITCODE -eq 0
    }
    catch {
        $false
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
}

# One value of the stack's environment file, or $null when the file or the name is not there.
# The file holds NAME=value lines and comments, as Compose reads it; quotes around a value go.
function Get-DeployEnvFileValue([string]$Name) {
    if (-not (Test-Path -LiteralPath $script:DeployEnvFile)) {
        return $null
    }

    $value = $null
    foreach ($line in [IO.File]::ReadAllLines($script:DeployEnvFile)) {
        if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=(.*)$' -and $Matches[1] -eq $Name) {
            $value = $Matches[2].Trim()
            if ($value.Length -ge 2 -and (($value[0] -eq '"' -and $value[-1] -eq '"') -or ($value[0] -eq "'" -and $value[-1] -eq "'"))) {
                $value = $value.Substring(1, $value.Length - 2)
            }
        }
    }

    $value
}

# The value that Compose gives a variable of the Compose file: the shell environment first, then
# the stack's environment file, then the default of the Compose file.
function Get-DeploySetting([string]$Name, [string]$Default) {
    $fromShell = [Environment]::GetEnvironmentVariable($Name)
    if ($fromShell) {
        return $fromShell
    }

    $fromFile = Get-DeployEnvFileValue $Name
    if ($fromFile) { $fromFile } else { $Default }
}

# The text of the ports that the stack publishes, resolved as Compose resolves them, so the port
# checks, the printed addresses, and the smoke test speak of the stack that really runs.
function Get-DeployEndpoints {
    $bind = Get-DeploySetting "STACK_BIND_ADDRESS" "127.0.0.1"
    $https = Get-DeploySetting "PROXY_HTTPS_PORT" "8443"
    $udp = Get-DeploySetting "WORKER_UDP_PORT" "28015"
    $advertised = Get-DeploySetting "WORKER_ADVERTISED_HOST" "127.0.0.1"
    [pscustomobject]@{
        Bind = $bind
        HttpsPort = [int]$https
        UdpPort = [int]$udp
        Url = "https://localhost:$https"
        Worker = "${advertised}:$udp"
    }
}

# The secrets that the Compose file requires, each with what it is, and what stands in for them in a
# call that needs none. The stand-in is a placeholder that the services and the worker refuse to
# start with outside Development.
$script:DeploySecrets = [ordered]@{
    POSTGRES_PASSWORD     = "The login of the game's database, which also provisions the other two."
    DIRECTORY_DB_PASSWORD = "The login of the directory's database."
    SOCIAL_DB_PASSWORD    = "The login of the social database."
    REDIS_PASSWORD        = "Redis, which only DirectoryService uses."
    SOCIAL_SERVICE_KEY    = "What SocialService presents to DirectoryService."
    GROUP_1_SECRET        = "What DirectoryService and the Shard Group group-1 present to each other."
    WORKER_1_SECRET       = "What the worker deploy-worker-1 presents to GameService."
}
$script:DeploySecretNames = @($script:DeploySecrets.Keys)
$script:DeployStandInSecret = "replace-with-a-secret-the-stack-never-started"

# Runs the action with what the Compose file requires. Without the environment file, which only a
# stack that never started lacks, the calls that need no secret, such as stop and down, still
# work: the required variables get the stand-in for this one call, and the environment is put
# back afterwards, because Compose reads the shell before the file and a value left behind would
# become the secret of a stack started later in the same shell.
function Invoke-WithDeployEnvironment([scriptblock]$Action) {
    $supplied = @()
    if (-not (Test-Path -LiteralPath $script:DeployEnvFile)) {
        foreach ($name in $script:DeploySecretNames) {
            if (-not [Environment]::GetEnvironmentVariable($name)) {
                [Environment]::SetEnvironmentVariable($name, $script:DeployStandInSecret)
                $supplied += $name
            }
        }
    }

    try {
        & $Action
    }
    finally {
        foreach ($name in $supplied) {
            [Environment]::SetEnvironmentVariable($name, $null)
        }
    }
}

# The arguments that start every Docker Compose call of the stack, with the telemetry overlay when
# asked.
function Get-DeployComposeArguments([switch]$Telemetry) {
    $arguments = @("compose", "-p", $script:DeployProject, "-f", $script:DeployComposeFile)
    if ($Telemetry) {
        $arguments += @("-f", $script:DeployTelemetryFile)
    }

    if (Test-Path -LiteralPath $script:DeployEnvFile) {
        $arguments += @("--env-file", $script:DeployEnvFile)
    }

    $arguments
}

# Runs docker with the stack's Compose arguments and returns its exit code; its output goes to the
# console. Windows PowerShell 5.1 turns native stderr into errors under "Stop", so errors stay
# suspended while it runs and the exit code decides.
function Invoke-DeployCompose([string[]]$Arguments, [switch]$Telemetry) {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $all = @(Get-DeployComposeArguments -Telemetry:$Telemetry) + $Arguments
        Invoke-WithDeployEnvironment {
            & docker @all | Out-Host
            $LASTEXITCODE
        }
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
}

# Runs docker with the stack's Compose arguments and returns its exit code and its standard output
# lines; the error output goes to the console.
function Get-DeployComposeLines([string[]]$Arguments, [switch]$Telemetry) {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $all = @(Get-DeployComposeArguments -Telemetry:$Telemetry) + $Arguments
        Invoke-WithDeployEnvironment {
            $lines = @(& docker @all)
            $exitCode = $LASTEXITCODE
            [pscustomobject]@{ ExitCode = $exitCode; Lines = @($lines | ForEach-Object { "$_" }) }
        }
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
}

# Runs docker with other arguments and returns its exit code and output lines.
function Get-DeployDockerLines([string[]]$Arguments) {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $lines = @(& docker @Arguments 2>&1)
        $exitCode = $LASTEXITCODE
        [pscustomobject]@{ ExitCode = $exitCode; Lines = @($lines | ForEach-Object { "$_" }) }
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
}

# A random secret of hexadecimal digits, which no connection string or header treats specially.
function New-DeployRandomSecret([int]$ByteCount = 24) {
    $bytes = New-Object byte[] $ByteCount
    $generator = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $generator.GetBytes($bytes)
    }
    finally {
        $generator.Dispose()
    }

    -join ($bytes | ForEach-Object { $_.ToString("x2") })
}

# Gives a file from before a secret existed that secret, and changes none that it has: the
# passwords of a live volume are in it. The three secrets that the first file already had are never
# made up here, because a stack without its own would only look repaired.
function Add-DeployMissingSecrets {
    $later = @($script:DeploySecretNames | Where-Object { $_ -notin @("POSTGRES_PASSWORD", "REDIS_PASSWORD", "WORKER_1_SECRET") })
    foreach ($name in @($later | Where-Object { -not (Get-DeployEnvFileValue $_) })) {
        [IO.File]::AppendAllText($script:DeployEnvFile, "`n$name=$(New-DeployRandomSecret)`n", (New-Object Text.UTF8Encoding $false))
    }
}

# Writes the environment file with new random secrets. It never prints them.
function New-DeployEnvFile {
    $lines = @(
        "# Made by tools/New-DeploySecrets.ps1 for the production-like stack. Git ignores this file.",
        "# The database passwords live inside the PostgreSQL volume once the stack ran, so changing them here",
        "# alone does not change them: remove the volumes first with tools/Stop-DeployStack.ps1 -RemoveVolumes."
    )
    foreach ($name in $script:DeploySecretNames) {
        $lines += "# $($script:DeploySecrets[$name])", "$name=$(New-DeployRandomSecret)"
    }

    $content = ($lines -join "`n") + "`n"
    [IO.File]::WriteAllText($script:DeployEnvFile, $content, (New-Object Text.UTF8Encoding $false))
    # Only the owner reads it where the platform has such permissions.
    if (Get-Command chmod -ErrorAction SilentlyContinue) {
        & chmod 600 $script:DeployEnvFile
    }
}

# The state of every container of the stack: Service, State, Health (empty without a health
# check), and ExitCode. Compose prints one JSON object per line, or an array in older versions.
function Get-DeployContainers([switch]$Telemetry) {
    $result = Get-DeployComposeLines @("ps", "-a", "--format", "json") -Telemetry:$Telemetry
    if ($result.ExitCode -ne 0) {
        return @()
    }

    $containers = New-Object System.Collections.Generic.List[object]
    foreach ($line in $result.Lines) {
        $text = $line.Trim()
        if (-not $text) { continue }
        $parsed = $text | ConvertFrom-Json
        if ($parsed -is [System.Array]) {
            foreach ($item in $parsed) { $containers.Add($item) }
        }
        else {
            $containers.Add($parsed)
        }
    }

    $containers.ToArray()
}

# Waits until every long-running service is healthy and no setup job failed.
# Returns $true, or $false after printing why not.
function Wait-DeployStackHealthy([int]$TimeoutSeconds = 300, [switch]$Telemetry) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $nextReport = Get-Date
    while ((Get-Date) -lt $deadline) {
        $containers = @(Get-DeployContainers -Telemetry:$Telemetry)
        $problems = @()
        $waiting = @()
        foreach ($service in $script:DeployLongRunningServices) {
            $container = $containers | Where-Object { $_.Service -eq $service } | Select-Object -First 1
            if (-not $container) { $waiting += "$service (not created)"; continue }
            if ($container.State -in @("exited", "dead")) { $problems += "$service $($container.State) with exit code $($container.ExitCode)"; continue }
            if ($container.Health -ne "healthy") { $waiting += "$service ($($container.State), $($container.Health))" }
        }

        foreach ($job in @($containers | Where-Object { $_.Service -in $script:DeploySetupJobs })) {
            if ($job.State -eq "exited" -and $job.ExitCode -ne 0) {
                $problems += "$($job.Service) exited with code $($job.ExitCode)"
            }
        }

        if ($problems.Count -gt 0) {
            Write-DeployStep ("Not healthy: " + ($problems -join "; "))
            return $false
        }

        if ($waiting.Count -eq 0) {
            return $true
        }

        if ((Get-Date) -ge $nextReport) {
            Write-DeployStep ("Waiting for " + ($waiting -join ", "))
            $nextReport = (Get-Date).AddSeconds(10)
        }

        Start-Sleep -Seconds 2
    }

    Write-DeployStep "The stack was not healthy within $TimeoutSeconds seconds."
    $false
}

# The last lines of one service's log, for a failure report. Never the secrets: the services log
# none, and the lines are only read here.
function Write-DeployLogTail([string]$Service, [int]$Lines = 40, [switch]$Telemetry) {
    $result = Get-DeployComposeLines @("logs", "--no-color", "--no-log-prefix", "--tail", "$Lines", $Service) -Telemetry:$Telemetry
    Write-Host "---- $Service (last $Lines lines)"
    $result.Lines | ForEach-Object { Write-Host "  $_" }
}

# Whether a TCP or UDP port can be bound on an address, so a stack that cannot publish its port
# says so before Docker does with a less helpful message.
function Test-DeployPortFree([string]$Address, [int]$Port, [string]$Protocol) {
    $ip = [Net.IPAddress]::Parse($Address)
    try {
        if ($Protocol -eq "udp") {
            $socket = New-Object Net.Sockets.UdpClient((New-Object Net.IPEndPoint($ip, $Port)))
            $socket.Close()
        }
        else {
            $listener = New-Object Net.Sockets.TcpListener($ip, $Port)
            $listener.Start()
            $listener.Stop()
        }

        $true
    }
    catch [Net.Sockets.SocketException] {
        $false
    }
}

# The folder where the stack's root certificate goes for clients, below artifacts, which Git ignores.
function Get-DeployCaPath {
    Join-Path $script:DeployRoot "artifacts/deploy-stack/root-ca.crt"
}

# Copies the root certificate of the proxy's own certificate authority out of the proxy's data
# volume, which is what a client trusts to reach the stack over TLS. Returns the path, or $null.
function Export-DeployCaCertificate([switch]$Telemetry) {
    $path = Get-DeployCaPath
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path) | Out-Null
    $result = Get-DeployComposeLines @("cp", "proxy:/data/caddy/pki/authorities/local/root.crt", $path) -Telemetry:$Telemetry
    if ($result.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $path)) {
        return $null
    }

    $path
}
