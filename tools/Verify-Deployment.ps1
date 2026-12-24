# Checks the deploy files of the production-like stack without starting it: deploy/Dockerfile,
# .dockerignore, deploy/docker-compose.production-like.yml with its telemetry overlay, and the
# generator of its secrets. Needs Docker Compose to render the Compose file; nothing is built,
# started, or left behind. CI and tools/Test-Changes.ps1 run it. docs/DEPLOYMENT.md describes the
# rules.
#
# What it holds the files to:
#   - every image tag is pinned to a version, so Dependabot has something to update;
#   - no secret has a default: the Compose file does not render without each of them;
#   - PostgreSQL and Redis publish no port, and every published port binds a chosen address;
#   - the processes of DirectoryService and those of GameService each have the same settings, every
#     caller knows all of them, and PostgreSQL has room for their full connection pools;
#   - each service gets its own database and secrets only, and GameService starts without the
#     directory;
#   - the proxy sends a request to the right service, and answers 404 for /internal before it
#     forwards anything, also below the prefix of the Shard Group;
#   - every service has a health check and a restart policy, a read-only root file system, the two
#     services and the worker a grace period at least 5 seconds longer than their shutdown timeout,
#     which is 30 seconds for the services and 40 for the worker unless the Compose file sets it,
#     and the containers that run .NET or the proxy drop every capability;
#   - Git ignores the secrets file, and the build context holds no client, art, or tests;
#   - the generator makes distinct random secrets of enough length and prints none, and gives a file
#     from before what it lacks without changing what it has.
$ErrorActionPreference = "Stop"
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
. (Join-Path $PSScriptRoot "DeployStackCommon.ps1")

$problems = New-Object System.Collections.Generic.List[string]
function Add-Problem([string]$Message) {
    $problems.Add($Message)
    Write-Host "  $Message"
}

# Docker prints its own errors, which these checks expect for the cases that must fail.
function Invoke-Compose([string[]]$Arguments, [hashtable]$Environment = @{}) {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    $saved = @{}
    foreach ($name in $Environment.Keys) {
        $saved[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $Environment[$name])
    }

    try {
        $lines = @(& docker compose -p shooter-mmo-deploy-verify @Arguments 2>&1)
        [pscustomobject]@{ ExitCode = $LASTEXITCODE; Lines = @($lines | ForEach-Object { "$_" }) }
    }
    finally {
        foreach ($name in $saved.Keys) {
            Set-Item -LiteralPath "Env:$name" -Value $saved[$name]
        }

        $ErrorActionPreference = $previousPreference
    }
}

function Invoke-GitCheckIgnore([string]$Path) {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & git -C $repositoryRoot check-ignore -q $Path 2>$null
        $LASTEXITCODE -eq 0
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
}

if (-not (Test-DeployDocker)) {
    Write-Host "Docker Compose is not available, and the Compose file cannot be rendered without it."
    exit 2
}

$composeFile = $script:DeployComposeFile
$telemetryFile = $script:DeployTelemetryFile
$dummy = @{
    POSTGRES_PASSWORD = "verify-only-postgres-value"
    REDIS_PASSWORD = "verify-only-redis-value"
    WORKER_1_SECRET = "verify-only-worker-value"
    SOCIAL_SERVICE_KEY = "verify-only-social-service-value"
    SOCIAL_DB_PASSWORD = "verify-only-social-database-value"
    DIRECTORY_DB_PASSWORD = "verify-only-directory-database-value"
    GROUP_1_SECRET = "verify-only-shard-group-value"
}
if ((($dummy.Keys | Sort-Object) -join ",") -ne (($script:DeploySecretNames | Sort-Object) -join ",")) {
    Add-Problem "The secrets of DeployStackCommon.ps1 are not the ones that these checks know."
}

# The variables of the host must not decide what is rendered: the settings with defaults are unset.
$environment = @{}
foreach ($name in $dummy.Keys) { $environment[$name] = $dummy[$name] }
foreach ($name in @("STACK_BIND_ADDRESS", "PROXY_HTTPS_PORT", "WORKER_UDP_PORT", "WORKER_ADVERTISED_HOST", "EDGE_SUBNET")) { $environment[$name] = $null }

Write-Host "== Compose file"
$render = Invoke-Compose @("-f", $composeFile, "config", "--format", "json") $environment
if ($render.ExitCode -ne 0) {
    Add-Problem "The Compose file does not render: $($render.Lines -join ' ')"
}
else {
    $config = ($render.Lines -join "`n") | ConvertFrom-Json

    $overlay = Invoke-Compose @("-f", $composeFile, "-f", $telemetryFile, "config", "-q") $environment
    if ($overlay.ExitCode -ne 0) {
        Add-Problem "The telemetry overlay does not render with the Compose file: $($overlay.Lines -join ' ')"
    }

    # No secret has a default: without any one of them, rendering stops.
    foreach ($secret in $dummy.Keys) {
        $without = @{}
        foreach ($name in $environment.Keys) { $without[$name] = $environment[$name] }
        $without[$secret] = $null
        if ((Invoke-Compose @("-f", $composeFile, "config", "-q") $without).ExitCode -eq 0) {
            Add-Problem "The Compose file renders without $secret, so the secret has a default."
        }
    }

    $names = @($config.services.PSObject.Properties | ForEach-Object { $_.Name })
    $directoryServices = @($names | Where-Object { $_ -match '^directory-service(-\d+)?$' } | Sort-Object)
    $gameServices = @($names | Where-Object { $_ -match '^game-service(-\d+)?$' } | Sort-Object)
    $jobs = @("directory-init", "directory-migrate", "migrate", "social-init")
    $expected = $jobs + @("postgres", "redis", "directory-service", "directory-service-2", "game-service", "game-service-2", "social-service", "simulation-worker", "proxy")
    if ((($names | Sort-Object) -join ",") -ne (($expected | Sort-Object) -join ",")) {
        Add-Problem "The Compose file has the services $($names -join ', '), not $($expected -join ', ')."
    }

    if (((@($script:DeployLongRunningServices) + $script:DeploySetupJobs | Sort-Object) -join ",") -ne (($expected | Sort-Object) -join ",")) {
        Add-Problem "DeployStackCommon.ps1 does not wait for exactly the services of the Compose file."
    }

    foreach ($name in $names) {
        $service = $config.services.$name
        $longRunning = $name -notin $jobs
        $ports = @($service.ports | Where-Object { $_ })
        if ($name -notin @("simulation-worker", "proxy") -and $ports.Count -gt 0) {
            Add-Problem "$name publishes a port; it is reachable inside the stack only."
        }

        foreach ($port in $ports) {
            if ($port.host_ip -ne "127.0.0.1") {
                Add-Problem "$name publishes $($port.published) on '$($port.host_ip)', not on 127.0.0.1 by default."
            }
        }

        if ($longRunning -and -not $service.healthcheck) { Add-Problem "$name has no health check." }
        if ($longRunning -and $service.restart -notin @("unless-stopped", "always")) { Add-Problem "$name has no restart policy." }
        if (-not $longRunning -and $service.restart -ne "no") { Add-Problem "$name is a one-shot job and must not restart." }
        if ($service.image -match ':latest$' -or ($service.image -notmatch ':' -and -not $service.build)) {
            Add-Problem "$name uses the image '$($service.image)' without a pinned version."
        }

        if (-not $service.build -and $service.image -notmatch ':\d+\.\d+') {
            Add-Problem "$name pins no version of '$($service.image)'; use a tag such as 16.16-alpine."
        }

        if ($service.read_only -ne $true) { Add-Problem "$name has a writable root file system." }
        if ($name -notin @("postgres", "redis") -and ($service.cap_drop -notcontains "ALL")) {
            Add-Problem "$name does not drop its capabilities."
        }

        # The host's shutdown timeout, from the setting that the Compose file gives it or else the
        # default of the service, which docs/SERVICE_FEATURES.md lists. The runtime must wait for the
        # whole orderly stop and then some, or it kills the process while it still saves its players.
        $shutdowns = @{
            "directory-service" = @{ Key = "Http__ShutdownTimeoutSeconds"; Default = 30 }
            "game-service"      = @{ Key = "Http__ShutdownTimeoutSeconds"; Default = 30 }
            "simulation-worker" = @{ Key = "SimulationWorker__ShutdownTimeoutSeconds"; Default = 40 }
        }
        $kind = $name -replace '-\d+$', ''
        if ($shutdowns.ContainsKey($kind)) {
            $grace = [string]$service.stop_grace_period
            # Compose renders a duration as 45s, 1m0s, or 2m30s.
            $seconds = if ($grace -match '^(?:(\d+)m)?(?:(\d+)s)?$' -and $grace) {
                (60 * [int]"0$($Matches[1])") + [int]"0$($Matches[2])"
            } else { 0 }
            $timeout = $shutdowns[$kind].Default
            $configured = $service.environment.PSObject.Properties[$shutdowns[$kind].Key]
            if ($configured -and "$($configured.Value)" -match '^\d+$') { $timeout = [int]"$($configured.Value)" }
            if ($seconds -lt $timeout + 5) {
                Add-Problem "$name waits $grace for its stop; the host's shutdown timeout is $timeout s, so the grace period must be at least 5 s longer."
            }
        }
    }

    # What each service and its job need outside Development, from the rendered environment, and what
    # belongs to the other one: Redis, the social key and the accounts are the directory's.
    $group = "group-1"
    $services = @(
        @{
            Name     = "DirectoryService"
            Members  = $directoryServices
            Job      = "directory-migrate"
            Required = @{
                "ConnectionStrings__Directory"               = "*Database=shooter_directory;Username=shooter_directory;Password=$($dummy.DIRECTORY_DB_PASSWORD);*"
                "ConnectionStrings__Redis"                   = "*password=$($dummy.REDIS_PASSWORD)"
                "Social__ServiceKey"                         = $dummy.SOCIAL_SERVICE_KEY
                "ServiceAuthentication__ShardGroups__$group" = $dummy.GROUP_1_SECRET
                "ShardGroups__${group}__ServiceAddresses"    = "*"
                "ShardGroups__${group}__PublicAddress"       = "/groups/$group"
            }
            Foreign  = @("ConnectionStrings__Postgres", "Directory__Secret", "SIMULATION_WORKER_SERVICE_SECRET")
        }
        @{
            Name     = "GameService"
            Members  = $gameServices
            Job      = "migrate"
            Required = @{
                "ConnectionStrings__Postgres" = "*Database=shooter_mmo;Username=shooter_mmo;Password=$($dummy.POSTGRES_PASSWORD);*"
                "Directory__ServiceAddresses" = "*"
                "Directory__Secret"           = $dummy.GROUP_1_SECRET
            }
            Foreign  = @("ConnectionStrings__Directory", "ConnectionStrings__Redis", "Social__ServiceKey", "ServiceAuthentication__ShardGroups__$group", "SIMULATION_WORKER_SERVICE_SECRET")
        }
    )
    $needed = 24 + 10
    foreach ($entry in $services) {
        foreach ($name in ($entry.Members + $entry.Job)) {
            $values = $config.services.$name.environment
            if ($values.DOTNET_ENVIRONMENT -ne "Production") { Add-Problem "$name does not run in the Production environment." }
            foreach ($required in @("AllowedHosts", "Http__TrustedProxies")) {
                if (-not $values.$required) { Add-Problem "$name sets no $required." }
            }

            if ("$($values.AllowedHosts)" -match '\*|0\.0\.0\.0|\[::\]') { Add-Problem "$name allows any host." }
            foreach ($key in $entry.Required.Keys) {
                if (-not $values.$key -or "$($values.$key)" -notlike $entry.Required[$key]) { Add-Problem "$name does not have the $key that belongs to it." }
            }

            foreach ($key in $entry.Foreign) {
                if ($values.PSObject.Properties.Name -contains $key) { Add-Problem "$name has $key, which is not $($entry.Name)'s in this stack." }
            }
        }

        # Any process answers any call, so they share every setting: the databases, Redis and its key
        # prefix, the secrets, the time limits. Only the name that telemetry tells them apart by may differ.
        $settings = @($entry.Members | ForEach-Object {
                $values = $config.services.$_.environment
                ($values.PSObject.Properties | Where-Object { $_.Name -ne "Telemetry__ServiceInstanceId" } | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join "`n"
            } | Select-Object -Unique)
        if ($settings.Count -ne 1) { Add-Problem "The $($entry.Name) processes do not have the same settings." }

        $values = $config.services.($entry.Members[0]).environment
        $allowed = "$($values.AllowedHosts)" -split ";"
        foreach ($name in $entry.Members) {
            if ($allowed -notcontains $name) { Add-Problem "AllowedHosts does not hold $name, so $($entry.Name) refuses the calls that name it." }
        }

        # Every process may fill its pool. The rest is the 24 of SocialService's pool, and 10 for
        # an operator's commands and the connections that PostgreSQL keeps for its superuser.
        $poolSetting = $values.PSObject.Properties["Database__MaximumPoolSize"]
        $needed += $entry.Members.Count * $(if ($poolSetting) { [int]"$($poolSetting.Value)" } else { 64 })
    }

    $maximum = if (($config.services.postgres.command -join " ") -match 'max_connections=(\d+)') { [int]$Matches[1] } else { 100 }
    if ($maximum -lt $needed) { Add-Problem "PostgreSQL allows $maximum connections, and DirectoryService, GameService, SocialService, and an operator may need $needed." }

    # The import is the only thing that reads both databases, and it runs as the directory's job.
    foreach ($name in $names) {
        $values = $config.services.$name.environment
        if ($name -ne "directory-migrate" -and $values -and $values.PSObject.Properties.Name -contains "Import__GameDatabase") { Add-Problem "$name has the game database of the import, which only directory-migrate needs." }
    }
    if ("$($config.services.'directory-migrate'.environment.Import__GameDatabase)" -notlike $services[1].Required["ConnectionStrings__Postgres"]) { Add-Problem "directory-migrate cannot import, because it does not have the game's database." }

    # A group starts and plays on while the directory is down.
    foreach ($name in ($gameServices + "migrate")) {
        $waitsFor = @($config.services.$name.depends_on.PSObject.Properties.Name | Where-Object { $_ -like "directory-*" -or $_ -eq "redis" })
        if ($waitsFor.Count -gt 0) { Add-Problem "$name waits for $($waitsFor -join ', '), and a Shard Group must start without the directory." }
    }

    # The addresses that a caller holds are those of every process.
    $callers = @(
        @{ Caller = "simulation-worker"; Key = "SimulationWorker__GameServiceBaseUrl"; Members = $gameServices }
        @{ Caller = "directory-service"; Key = "ShardGroups__${group}__ServiceAddresses"; Members = $gameServices }
        @{ Caller = "game-service"; Key = "Directory__ServiceAddresses"; Members = $directoryServices }
        @{ Caller = "social-service"; Key = "Social__DirectoryServiceBaseUrl"; Members = $directoryServices }
    )
    foreach ($entry in $callers) {
        $expectedAddresses = ($entry.Members | ForEach-Object { "http://${_}:8080" }) -join ";"
        $addresses = "$($config.services.($entry.Caller).environment.($entry.Key))"
        if ($addresses -ne $expectedAddresses) { Add-Problem "$($entry.Caller) calls '$addresses', not every process ($expectedAddresses)." }
    }

    # The routes of the proxy, line by line without comments. The smoke test asks the running proxy.
    $caddyfile = (@(Get-Content -LiteralPath (Join-Path $repositoryRoot "deploy/Caddyfile") | ForEach-Object { ($_ -replace '(^|\s)#.*$', '').Trim() } | Where-Object { $_ }) -join "`n")
    $directoryUpstreams = ($directoryServices | ForEach-Object { "${_}:8080" }) -join " "
    $gameUpstreams = ($gameServices | ForEach-Object { "${_}:8080" }) -join " "
    $routes = @(
        "@internal path /internal /internal/*"
        "route {"
        "respond @internal 404"
        "handle /groups/$group/* {"
        "route {"
        "uri strip_prefix /groups/$group"
        "respond @internal 404"
        "import service $gameUpstreams"
        "}"
        "}"
        "handle /social {"
        "reverse_proxy social-service:8080"
        "}"
        "handle {"
        "import service $directoryUpstreams"
        "}"
        "}"
    ) -join "`n"
    if (-not $caddyfile.Contains($routes)) { Add-Problem "The routes of deploy/Caddyfile are not the checked ones: 404 for /internal before anything is forwarded, the group's requests without their prefix and checked again to every GameService, and the rest to every DirectoryService." }
    if ([regex]::Matches($caddyfile, '(?m)^(reverse_proxy|import|php_fastcgi)\s').Count -ne 4) { Add-Problem "deploy/Caddyfile forwards somewhere outside its checked routes." }
    if (-not $caddyfile.Contains("(service) {`nreverse_proxy {args[:]} {")) { Add-Problem "The two services must share the proxy's policy, retries, health check and timeouts." }

    $social = $config.services.'social-service'.environment
    if ($social.Social__ServiceKey -ne $dummy.SOCIAL_SERVICE_KEY -or
        $social.ConnectionStrings__Social -notlike "*Username=shooter_social;Password=$($dummy.SOCIAL_DB_PASSWORD);*" -or
        $social.ConnectionStrings__Postgres -or $social.ConnectionStrings__Directory -or $social.SimulationWorker__GameServiceSecret) {
        Add-Problem "SocialService must use its own service key and database login."
    }

    $worker = $config.services.'simulation-worker'.environment
    if ($worker.DOTNET_ENVIRONMENT -ne "Production") { Add-Problem "simulation-worker does not run in the Production environment." }
    if ($worker.SimulationWorker__GameServiceSecret -ne $dummy.WORKER_1_SECRET) { Add-Problem "The worker's secret does not come from WORKER_1_SECRET." }
    if ($worker.PSObject.Properties.Name -contains "ConnectionStrings__Redis") { Add-Problem "simulation-worker gets the Redis connection string, which it never uses." }
    $held = $config.services.'game-service'.environment."ServiceAuthentication__SimulationWorkers__$($worker.SimulationWorker__SimulationWorkerId)"
    if ($held -ne $dummy.WORKER_1_SECRET) { Add-Problem "GameService holds no secret for the worker id $($worker.SimulationWorker__SimulationWorkerId)." }
    if (-not $worker.SimulationWorker__HealthFilePath) { Add-Problem "The worker has no health file for its health check." }
    if ($worker.SimulationWorker__AdvertisedHost -in @("0.0.0.0", "::", "")) { Add-Problem "The worker advertises a wildcard address." }

    # The trusted proxies are exactly the edge network, which only the proxy and the processes of
    # the two services join.
    $edge = $config.networks.edge
    foreach ($name in ($directoryServices + $gameServices)) {
        $trusted = $config.services.$name.environment.Http__TrustedProxies
        if ($edge.ipam.config[0].subnet -ne $trusted) { Add-Problem "Http:TrustedProxies of $name is '$trusted', not the edge network $($edge.ipam.config[0].subnet)." }
    }

    $edgeMembers = @($names | Where-Object { $config.services.$_.networks.PSObject.Properties.Name -contains "edge" })
    if ((($edgeMembers | Sort-Object) -join ",") -ne ((($directoryServices + $gameServices + "proxy") | Sort-Object) -join ",")) { Add-Problem "The edge network holds $($edgeMembers -join ', '), not only the proxy, DirectoryService and GameService." }
    if ($edge.internal -ne $true -or $config.networks.backend.internal -ne $true) { Add-Problem "The edge and backend networks must be internal." }
}

Write-Host "== Dockerfile"
$dockerfile = Get-Content -LiteralPath (Join-Path $repositoryRoot "deploy/Dockerfile")
$stages = @($dockerfile | ForEach-Object { if ($_ -match '^\s*FROM\s+\S+\s+AS\s+(\S+)') { $Matches[1] } })
foreach ($line in $dockerfile) {
    if ($line -match '^\s*FROM\s+(\S+)') {
        $image = $Matches[1]
        if ($stages -contains $image) { continue }
        if ($image -notmatch ':\d+\.\d+' -or $image -match ':latest') {
            Add-Problem "The Dockerfile uses '$image' without a pinned version."
        }
    }
}

$targets = @("directory-service", "game-service", "social-service", "simulation-worker")
foreach ($target in $targets) {
    if (-not ($dockerfile | Where-Object { $_ -match "^\s*FROM\s+\S+\s+AS\s+$target\s*$" })) { Add-Problem "The Dockerfile has no target $target." }
}

if (@($dockerfile | Where-Object { $_ -match '^\s*USER\s+' }).Count -lt $targets.Count) { Add-Problem "All runtime stages must set USER, so no service runs as root." }
if (@($dockerfile | Where-Object { $_ -match 'dotnet restore .*--locked-mode' }).Count -eq 0) { Add-Problem "The Dockerfile must restore with --locked-mode." }

Write-Host "== Build context"
$ignore = @(Get-Content -LiteralPath (Join-Path $repositoryRoot ".dockerignore") | Where-Object { $_ -and -not $_.StartsWith("#") })
if ($ignore[0] -ne "**") { Add-Problem ".dockerignore must start by ignoring everything (**) and then allow what the images build." }
foreach ($unwanted in @("src/Client", "art", "artifacts", "tools", "tests", "docs")) {
    if ($ignore | Where-Object { $_.StartsWith("!$unwanted") }) { Add-Problem ".dockerignore lets $unwanted into the build context." }
}

Write-Host "== Secrets"
$ignored = Invoke-GitCheckIgnore "deploy/stack.env"
if (-not $ignored) { Add-Problem "Git does not ignore deploy/stack.env." }
$temporary = Join-Path ([IO.Path]::GetTempPath()) ("verify-deploy-" + [Guid]::NewGuid().ToString("N") + ".env")
try {
    $script:DeployEnvFile = $temporary
    $output = @(New-DeployEnvFile)
    $values = @{}
    foreach ($line in [IO.File]::ReadAllLines($temporary)) {
        if ($line -match '^([A-Z0-9_]+)=(.*)$') { $values[$Matches[1]] = $Matches[2] }
    }

    foreach ($name in $dummy.Keys) {
        if (-not $values.ContainsKey($name)) { Add-Problem "The secret generator does not write $name."; continue }
        if ($values[$name].Length -lt 32) { Add-Problem "The generated $name is shorter than 32 characters." }
        if ($values[$name] -notmatch '^[0-9a-f]+$') { Add-Problem "The generated $name is not plain hexadecimal, which connection strings need." }
        if (($output -join "`n").Contains($values[$name])) { Add-Problem "The secret generator printed $name." }
    }

    if (@($values.Values | Select-Object -Unique).Count -ne $values.Count) { Add-Problem "The generated secrets are not distinct." }

    # The scripts speak of the endpoints that Compose really uses: the shell first, then the file.
    $savedPort = $env:PROXY_HTTPS_PORT
    $savedUdp = $env:WORKER_UDP_PORT
    try {
        $env:PROXY_HTTPS_PORT = $null
        $env:WORKER_UDP_PORT = $null
        [IO.File]::AppendAllText($temporary, "PROXY_HTTPS_PORT=9443`n# WORKER_UDP_PORT=1`nWORKER_UDP_PORT = `"29015`"`n")
        $fromFile = Get-DeployEndpoints
        if ($fromFile.HttpsPort -ne 9443 -or $fromFile.Url -ne "https://localhost:9443") { Add-Problem "The endpoints ignore PROXY_HTTPS_PORT of the environment file." }
        if ($fromFile.UdpPort -ne 29015) { Add-Problem "The endpoints ignore WORKER_UDP_PORT of the environment file." }
        $env:PROXY_HTTPS_PORT = "9555"
        if ((Get-DeployEndpoints).HttpsPort -ne 9555) { Add-Problem "The shell does not override the environment file for PROXY_HTTPS_PORT, as it does in Compose." }
    }
    finally {
        $env:PROXY_HTTPS_PORT = $savedPort
        $env:WORKER_UDP_PORT = $savedUdp
    }
}
finally {
    Remove-Item -LiteralPath $temporary -ErrorAction SilentlyContinue
}

# A file from before SocialService and DirectoryService keeps what it has and gets what it lacks,
# once. The passwords of a live volume are in it.
try {
    [IO.File]::WriteAllText($temporary, "POSTGRES_PASSWORD=kept-1`nREDIS_PASSWORD=kept-2`nWORKER_1_SECRET=kept-3`nSOCIAL_DB_PASSWORD=kept-4")
    $output = @(Add-DeployMissingSecrets)
    $first = [IO.File]::ReadAllText($temporary)
    Add-DeployMissingSecrets
    if ([IO.File]::ReadAllText($temporary) -cne $first) { Add-Problem "A second start changes an environment file that has every secret." }
    if ($output.Count -gt 0) { Add-Problem "Adding the missing secrets prints something." }
    $kept = @("POSTGRES_PASSWORD", "REDIS_PASSWORD", "WORKER_1_SECRET", "SOCIAL_DB_PASSWORD" | ForEach-Object { Get-DeployEnvFileValue $_ }) -join ","
    if ($kept -cne "kept-1,kept-2,kept-3,kept-4") { Add-Problem "Adding the missing secrets changes one that the file has." }
    foreach ($name in @("SOCIAL_SERVICE_KEY", "DIRECTORY_DB_PASSWORD", "GROUP_1_SECRET")) {
        if ("$(Get-DeployEnvFileValue $name)" -notmatch '^[0-9a-f]{32,}$') { Add-Problem "An environment file from before gets no $name." }
    }
}
finally {
    Remove-Item -LiteralPath $temporary -ErrorAction SilentlyContinue
}

# Without the environment file a call gets stand-in secrets for that call only, and they are
# placeholders that the services refuse.
$saved = @{}
foreach ($name in $script:DeploySecretNames) { $saved[$name] = [Environment]::GetEnvironmentVariable($name) }
try {
    $script:DeployEnvFile = Join-Path ([IO.Path]::GetTempPath()) ("verify-deploy-missing-" + [Guid]::NewGuid().ToString("N") + ".env")
    foreach ($name in $script:DeploySecretNames) { Set-Item -LiteralPath "Env:$name" -Value $null }
    $env:REDIS_PASSWORD = "set-by-the-caller"
    $during = Invoke-WithDeployEnvironment { "$($env:POSTGRES_PASSWORD)|$($env:REDIS_PASSWORD)|$($env:WORKER_1_SECRET)" }
    if ($during -ne "$($script:DeployStandInSecret)|set-by-the-caller|$($script:DeployStandInSecret)") { Add-Problem "A call without the environment file does not get the stand-in secrets, or loses a value the caller set." }
    if ((Test-Path Env:POSTGRES_PASSWORD) -or (Test-Path Env:WORKER_1_SECRET)) { Add-Problem "A call without the environment file leaves its stand-in secrets in the shell, where a later start would use them." }
    if ($env:REDIS_PASSWORD -ne "set-by-the-caller") { Add-Problem "A call without the environment file removes a secret that the caller set." }
    if (-not $script:DeployStandInSecret.StartsWith("replace-with-")) { Add-Problem "The stand-in secret is not a placeholder that the services refuse." }
}
finally {
    foreach ($name in $script:DeploySecretNames) { Set-Item -LiteralPath "Env:$name" -Value $saved[$name] }
}

if ($problems.Count -gt 0) {
    Write-Host "Result: $($problems.Count) problems in the deploy files"
    exit 1
}

Write-Host "Result: the deploy files hold every rule"
exit 0
