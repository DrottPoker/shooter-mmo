# Checks the deploy files of the production-like stack without starting it: deploy/Dockerfile,
# .dockerignore, deploy/docker-compose.production-like.yml with its overlays, the routes of the proxy, and
# the generator of its secrets. The stack is rendered with one and with two Shard Groups and
# SocialService instances, and every rule holds for all of them. Needs Docker Compose to render the
# Compose file; nothing is built,
# started, or left behind. CI and tools/Test-Changes.ps1 run it. docs/DEPLOYMENT.md describes the
# rules.
#
# What it holds the files to:
#   - every image tag is pinned to a version, so Dependabot has something to update;
#   - no secret has a default: the Compose file does not render without each of them;
#   - PostgreSQL and Redis publish no port, and every published port binds a chosen address;
#   - the processes of DirectoryService, those of GameService and those of SocialService each have the
#     same settings, every caller knows all of them, and PostgreSQL has room for their full connection pools;
#   - each service gets its own database and secrets only, also of two Shard Groups, and GameService
#     starts without the directory;
#   - the second Shard Group has the shape and the settings of the first one, and its overlay changes
#     nothing else of the stack;
#   - the overlay of the second SocialService instance adds it to the proxy and changes nothing else;
#   - the proxy sends a request to the right service, and answers 404 for /internal before it
#     forwards anything, also below the prefix of each Shard Group;
#   - every service has a health check and a restart policy, a read-only root file system, the three
#     services and the worker a grace period at least 5 seconds longer than their shutdown timeout,
#     which is 30 seconds for the services and 40 for the worker unless the Compose file sets it,
#     and the containers that run .NET or the proxy drop every capability;
#   - Git ignores the secrets file, and the build context holds no client, art, or tests;
#   - the generator makes distinct random secrets of enough length and prints none, and gives a file
#     from before what it lacks without changing what it has;
#   - the scripts include the second Shard Group in every call from the moment the stack has one, and
#     only such a stack has its secrets, and the second SocialService instance as long as it has that.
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
$secondDummy = @{
    GROUP_2_DB_PASSWORD = "verify-only-second-group-database-value"
    GROUP_2_SECRET = "verify-only-second-group-value"
    WORKER_2_SECRET = "verify-only-second-worker-value"
}
if ((($dummy.Keys | Sort-Object) -join ",") -ne (($script:DeploySecretNames | Sort-Object) -join ",") -or
    (($secondDummy.Keys | Sort-Object) -join ",") -ne (($script:DeploySecondGroupSecretNames | Sort-Object) -join ",")) {
    Add-Problem "The secrets of DeployStackCommon.ps1 are not the ones that these checks know."
}

# The variables of the host must not decide what is rendered: the settings with defaults are unset.
$environment = @{}
foreach ($name in $dummy.Keys) { $environment[$name] = $dummy[$name] }
foreach ($name in @("STACK_BIND_ADDRESS", "PROXY_HTTPS_PORT", "WORKER_UDP_PORT", "WORKER_2_UDP_PORT", "WORKER_ADVERTISED_HOST", "EDGE_SUBNET", "POSTGRES_MAX_WAL_SIZE", "POSTGRES_SHARED_BUFFERS", "SOCIAL_SERVICES", "CONTENT_ASSET_RELEASE_URL")) { $environment[$name] = $null }

# The secrets of the second group are unset for a stack with one, which must not need them.
$environments = @{ 1 = $environment.Clone(); 2 = $environment.Clone() }
foreach ($name in $secondDummy.Keys) {
    $environments[1][$name] = $null
    $environments[2][$name] = $secondDummy[$name]
}

# The files after the first one, in the order in which the scripts add them.
$groupFiles = @{ 1 = @(); 2 = @("-f", $script:DeploySecondGroupFile) }
$socialFiles = @{ 1 = @(); 2 = @("-f", $script:DeploySecondSocialFile) }
$telemetryFiles = @{ 1 = @("-f", $telemetryFile); 2 = @("-f", $telemetryFile, "-f", $script:DeploySecondGroupTelemetryFile) }

# What a rendered value says, for a comparison.
function Get-Rendered($Value) { "$($Value | ConvertTo-Json -Depth 20 -Compress)" }

# A rendered service without some of its properties and settings, for a comparison.
function Get-RenderedShape($Service, [string[]]$WithoutProperties, [string]$WithoutSettings) {
    $shape = [ordered]@{}
    foreach ($property in $Service.PSObject.Properties | Sort-Object Name) {
        if ($property.Name -in $WithoutProperties) { continue }
        if ($property.Name -eq "environment") {
            $shape.environment = @($property.Value.PSObject.Properties | Where-Object { $_.Name -notmatch $WithoutSettings } |
                    Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" })
        }
        else {
            $shape[$property.Name] = $property.Value
        }
    }

    Get-Rendered $shape
}

# The configuration of the stack with this many Shard Groups and SocialService instances, held to every
# rule. Returns it, or nothing when it does not render.
function Test-RenderedStack([int]$ShardGroups, [int]$SocialServices = 1) {
    $files = @("-f", $composeFile) + $socialFiles[$SocialServices] + $groupFiles[$ShardGroups]
    $environment = $environments[$ShardGroups]
    $render = Invoke-Compose ($files + @("config", "--format", "json")) $environment
    if ($render.ExitCode -ne 0) {
        Add-Problem "The Compose file does not render with $ShardGroups Shard Groups and $SocialServices SocialService instances: $($render.Lines -join ' ')"
        return
    }

    $config = ($render.Lines -join "`n") | ConvertFrom-Json

    # No secret has a default: without any one of them, rendering stops. The second SocialService brings none.
    $own = if ($SocialServices -eq 2) { @{} } elseif ($ShardGroups -eq 1) { $dummy } else { $secondDummy }
    foreach ($secret in $own.Keys) {
        $without = $environment.Clone()
        $without[$secret] = $null
        if ((Invoke-Compose ($files + @("config", "-q")) $without).ExitCode -eq 0) {
            Add-Problem "The Compose files render without $secret, so the secret has a default."
        }
    }

    $names = @($config.services.PSObject.Properties | ForEach-Object { $_.Name })
    $directoryServices = @($names | Where-Object { $_ -match '^directory-service(-\d+)?$' } | Sort-Object)
    $socialInstances = @($names | Where-Object { $_ -match '^social-service(-\d+)?$' } | Sort-Object)
    # Each Shard Group with what is its own.
    $groups = @(@(
        @{
            Id = "group-1"; Members = @($names | Where-Object { $_ -match '^game-service(-\d+)?$' } | Sort-Object); Job = "migrate"
            Database = "shooter_mmo"; Password = $dummy.POSTGRES_PASSWORD; Secret = $dummy.GROUP_1_SECRET
            Worker = "simulation-worker"; WorkerSecret = $dummy.WORKER_1_SECRET
        }
        @{
            Id = "group-2"; Members = @($names | Where-Object { $_ -match '^game-service-group-2(-\d+)?$' } | Sort-Object); Job = "migrate-group-2"
            Database = "shooter_group_2"; Password = $secondDummy.GROUP_2_DB_PASSWORD; Secret = $secondDummy.GROUP_2_SECRET
            Worker = "simulation-worker-group-2"; WorkerSecret = $secondDummy.WORKER_2_SECRET
        }
    ) | Select-Object -First $ShardGroups)
    $gameServices = @($groups | ForEach-Object { $_.Members })
    $workers = @($groups | ForEach-Object { $_.Worker })
    $jobs = @("directory-init", "directory-migrate", "migrate", "social-init")
    $expected = $jobs + @("postgres", "redis", "directory-service", "directory-service-2", "game-service", "game-service-2", "social-service", "simulation-worker", "proxy")
    if ($ShardGroups -eq 2) {
        $jobs += @("group-2-init", "migrate-group-2")
        $expected += @("group-2-init", "migrate-group-2", "game-service-group-2", "simulation-worker-group-2")
    }

    if ($SocialServices -eq 2) { $expected += "social-service-2" }

    if ((($names | Sort-Object) -join ",") -ne (($expected | Sort-Object) -join ",")) {
        Add-Problem "The Compose file has the services $($names -join ', '), not $($expected -join ', ')."
    }

    if (((@(Get-DeployServices $ShardGroups $SocialServices) + @(Get-DeployJobs $ShardGroups) | Sort-Object) -join ",") -ne (($expected | Sort-Object) -join ",")) {
        Add-Problem "DeployStackCommon.ps1 does not wait for exactly the services of the Compose file."
    }

    foreach ($name in $names) {
        $service = $config.services.$name
        $longRunning = $name -notin $jobs
        $ports = @($service.ports | Where-Object { $_ })
        if ($name -notin ($workers + "proxy") -and $ports.Count -gt 0) {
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
            "social-service"    = @{ Key = "Http__ShutdownTimeoutSeconds"; Default = 30 }
            "simulation-worker" = @{ Key = "SimulationWorker__ShutdownTimeoutSeconds"; Default = 40 }
        }
        $kind = $name -replace '(-group-\d+)?(-\d+)?$', ''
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
    $services = @(
        @{
            Name     = "DirectoryService"
            Members  = $directoryServices
            Job      = "directory-migrate"
            Required = @{
                "ConnectionStrings__Directory" = "*Database=shooter_directory;Username=shooter_directory;Password=$($dummy.DIRECTORY_DB_PASSWORD);*"
                "ConnectionStrings__Redis"     = "*password=$($dummy.REDIS_PASSWORD)"
                "Social__ServiceKey"           = $dummy.SOCIAL_SERVICE_KEY
            }
            Foreign  = @("ConnectionStrings__Postgres", "Directory__Secret", "SIMULATION_WORKER_SERVICE_SECRET")
        }
    )
    foreach ($group in $groups) {
        $services[0].Required["ServiceAuthentication__ShardGroups__$($group.Id)"] = $group.Secret
        $services[0].Required["ShardGroups__$($group.Id)__ServiceAddresses"] = "*"
        $services[0].Required["ShardGroups__$($group.Id)__PublicAddress"] = "/groups/$($group.Id)"
        $services += @{
            Name     = "GameService of $($group.Id)"
            Members  = $group.Members
            Job      = $group.Job
            Required = @{
                "ConnectionStrings__Postgres" = "*Database=$($group.Database);Username=$($group.Database);Password=$($group.Password);*"
                "Directory__ServiceAddresses" = "*"
                "Directory__Secret"           = $group.Secret
            }
            Foreign  = @("ConnectionStrings__Directory", "ConnectionStrings__Redis", "Social__ServiceKey", "ServiceAuthentication__ShardGroups__$($group.Id)", "SIMULATION_WORKER_SERVICE_SECRET")
        }
        # The default is group-1, so another group has to say who it is.
        if ($group.Id -ne "group-1") { $services[-1].Required["Directory__ShardGroupId"] = $group.Id }
    }

    # The pools of SocialService, also of a second instance that the stack may get at any time, and 10 for
    # an operator's commands and the connections that PostgreSQL keeps for its superuser.
    $needed = (2 * 24) + 10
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

        # Every process may fill its pool.
        $poolSetting = $values.PSObject.Properties["Database__MaximumPoolSize"]
        $needed += $entry.Members.Count * $(if ($poolSetting) { [int]"$($poolSetting.Value)" } else { 64 })
    }

    $command = $config.services.postgres.command -join " "
    foreach ($setting in @("max_wal_size=4GB", "shared_buffers=2GB")) {
        if ($command -notmatch "(^| )$setting( |$)") { Add-Problem "PostgreSQL does not start with $setting, which docs/CAPACITY.md measured for many players." }
    }

    if ([long]"0$($config.services.postgres.shm_size)" -lt 256MB) { Add-Problem "PostgreSQL has less than 256 MB of /dev/shm, which parallel queries fill." }

    $maximum = if ($command -match 'max_connections=(\d+)') { [int]$Matches[1] } else { 100 }
    if ($maximum -lt $needed) { Add-Problem "PostgreSQL allows $maximum connections, and DirectoryService, GameService, SocialService, and an operator may need $needed." }

    # The import is the only thing that reads both databases, and it runs as the directory's job.
    foreach ($name in $names) {
        $values = $config.services.$name.environment
        if ($name -ne "directory-migrate" -and $values -and $values.PSObject.Properties.Name -contains "Import__GameDatabase") { Add-Problem "$name has the game database of the import, which only directory-migrate needs." }
    }
    if ("$($config.services.'directory-migrate'.environment.Import__GameDatabase)" -notlike $services[1].Required["ConnectionStrings__Postgres"]) { Add-Problem "directory-migrate cannot import, because it does not have the game's database." }

    # A group starts and plays on while the directory is down.
    foreach ($name in ($gameServices + @($groups | ForEach-Object { $_.Job }))) {
        $waitsFor = @($config.services.$name.depends_on.PSObject.Properties.Name | Where-Object { $_ -like "directory-*" -or $_ -eq "redis" })
        if ($waitsFor.Count -gt 0) { Add-Problem "$name waits for $($waitsFor -join ', '), and a Shard Group must start without the directory." }
    }

    # A secret is in the services that need it and in no other: one Shard Group never holds what another
    # one presents, and neither does its worker.
    $holders = @{
        POSTGRES_PASSWORD     = @("postgres", "directory-init", "social-init", "directory-migrate", "migrate") + $groups[0].Members
        DIRECTORY_DB_PASSWORD = @("directory-init", "directory-migrate") + $directoryServices
        SOCIAL_DB_PASSWORD    = @("social-init") + $socialInstances
        REDIS_PASSWORD        = @("redis", "directory-migrate") + $directoryServices
        SOCIAL_SERVICE_KEY    = @("directory-migrate") + $socialInstances + $directoryServices
        GROUP_1_SECRET        = @("directory-migrate", "migrate") + $directoryServices + $groups[0].Members
        WORKER_1_SECRET       = @("migrate", "simulation-worker") + $groups[0].Members
    }
    if ($ShardGroups -eq 2) {
        $holders.POSTGRES_PASSWORD += "group-2-init"
        $holders.GROUP_2_DB_PASSWORD = @("group-2-init", "migrate-group-2") + $groups[1].Members
        $holders.GROUP_2_SECRET = @("directory-migrate", "migrate-group-2") + $directoryServices + $groups[1].Members
        $holders.WORKER_2_SECRET = @("migrate-group-2", "simulation-worker-group-2") + $groups[1].Members
    }
    foreach ($secret in $holders.Keys) {
        $value = if ($dummy.ContainsKey($secret)) { $dummy[$secret] } else { $secondDummy[$secret] }
        $holding = @($names | Where-Object { (Get-Rendered $config.services.$_).Contains($value) } | Sort-Object)
        if (($holding -join ",") -ne (($holders[$secret] | Sort-Object) -join ",")) { Add-Problem "$secret is in $($holding -join ', '), not in exactly $($holders[$secret] -join ', ')." }
    }

    # The addresses that a caller holds are those of every process.
    $callers = @(
        @{ Caller = "social-service"; Key = "Social__DirectoryServiceBaseUrl"; Members = $directoryServices }
    )
    foreach ($group in $groups) {
        $callers += @(
            @{ Caller = $group.Worker; Key = "SimulationWorker__GameServiceBaseUrl"; Members = $group.Members }
            @{ Caller = "directory-service"; Key = "ShardGroups__$($group.Id)__ServiceAddresses"; Members = $group.Members }
            @{ Caller = $group.Members[0]; Key = "Directory__ServiceAddresses"; Members = $directoryServices }
        )
    }
    foreach ($entry in $callers) {
        $expectedAddresses = ($entry.Members | ForEach-Object { "http://${_}:8080" }) -join ";"
        $addresses = "$($config.services.($entry.Caller).environment.($entry.Key))"
        if ($addresses -ne $expectedAddresses) { Add-Problem "$($entry.Caller) calls '$addresses', not every process ($expectedAddresses)." }
    }

    $social = $config.services.'social-service'.environment
    if ($social.Social__ServiceKey -ne $dummy.SOCIAL_SERVICE_KEY -or
        $social.ConnectionStrings__Social -notlike "*Username=shooter_social;Password=$($dummy.SOCIAL_DB_PASSWORD);*" -or
        $social.ConnectionStrings__Postgres -or $social.ConnectionStrings__Directory -or $social.SimulationWorker__GameServiceSecret) {
        Add-Problem "SocialService must use its own service key and database login."
    }

    # Any instance takes any player, so they are the same but for their names, and the proxy knows them all.
    foreach ($name in $socialInstances) {
        if ((Get-Rendered $config.services.$name) -cne (Get-Rendered $config.services.'social-service')) { Add-Problem "$name does not have the shape and the settings of social-service." }
        if (("$($social.AllowedHosts)" -split ";") -notcontains $name) { Add-Problem "AllowedHosts does not hold $name, so SocialService refuses the health check of the proxy." }
    }
    $upstreams = if ($config.services.proxy.environment.SOCIAL_SERVICES) { "$($config.services.proxy.environment.SOCIAL_SERVICES)" } else { "social-service:8080" }
    if ($upstreams -ne (($socialInstances | ForEach-Object { "${_}:8080" }) -join " ")) { Add-Problem "The proxy divides the players over '$upstreams', not over every SocialService instance." }
    foreach ($group in $groups) {
        $name = $group.Worker
        $worker = $config.services.$name.environment
        if ($worker.DOTNET_ENVIRONMENT -ne "Production") { Add-Problem "$name does not run in the Production environment." }
        if ($worker.SimulationWorker__GameServiceSecret -ne $group.WorkerSecret) { Add-Problem "The secret of $name is not its own." }
        if ($worker.PSObject.Properties.Name -contains "ConnectionStrings__Redis") { Add-Problem "$name gets the Redis connection string, which it never uses." }
        $held = $config.services.($group.Members[0]).environment."ServiceAuthentication__SimulationWorkers__$($worker.SimulationWorker__SimulationWorkerId)"
        if ($held -ne $group.WorkerSecret) { Add-Problem "GameService of $($group.Id) holds no secret for the worker id $($worker.SimulationWorker__SimulationWorkerId)." }
        if (-not $worker.SimulationWorker__HealthFilePath) { Add-Problem "$name has no health file for its health check." }
        if ($worker.SimulationWorker__AdvertisedHost -in @("0.0.0.0", "::", "")) { Add-Problem "$name advertises a wildcard address." }
        if ("$($worker.SimulationWorker__AdvertisedUdpPort)" -ne "$(@($config.services.$name.ports)[0].published)") { Add-Problem "$name advertises another port than it publishes." }
    }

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

    # The proxy starts when every process that it forwards to is healthy.
    foreach ($name in ($directoryServices + $gameServices)) {
        if ($config.services.proxy.depends_on.$name.condition -ne "service_healthy") { Add-Problem "proxy does not wait for $name." }
    }

    # The export overlays reach every process that exports, and nothing else.
    $telemetry = Invoke-Compose ($files + $telemetryFiles[$ShardGroups] + @("config", "--format", "json")) $environment
    if ($telemetry.ExitCode -ne 0) {
        Add-Problem "The telemetry overlay does not render with $ShardGroups Shard Groups: $($telemetry.Lines -join ' ')"
    }
    else {
        $exporting = ($telemetry.Lines -join "`n") | ConvertFrom-Json
        $exporters = @($exporting.services.PSObject.Properties | Where-Object {
                $_.Value.environment.Telemetry__OtlpEndpoint -and $_.Value.networks.PSObject.Properties.Name -contains "observability"
            } | ForEach-Object { $_.Name } | Sort-Object)
        if (($exporters -join ",") -ne ((($directoryServices + $gameServices + $workers) | Sort-Object) -join ",")) { Add-Problem "With telemetry, $($exporters -join ', ') export, not every DirectoryService, GameService and SimulationWorker." }
    }

    $config
}

Write-Host "== Compose file"
$one = Test-RenderedStack 1

Write-Host "== Compose file with two Shard Groups"
$two = Test-RenderedStack 2
if ($one -and $two) {
    # Of the services that a stack with one group has, the overlay changes only what is left out here.
    foreach ($property in $one.services.PSObject.Properties) {
        $name = $property.Name
        $properties = @()
        $settings = '^$'
        if ($name -eq "postgres") { $properties = @("command") }
        if ($name -eq "proxy") { $properties = @("depends_on", "volumes") }
        if ($name -like "directory-*") { $settings = '__group-2(__|$)' }
        if ((Get-RenderedShape $property.Value $properties '^$') -cne (Get-RenderedShape $two.services.$name $properties $settings)) {
            Add-Problem "The overlay of the second Shard Group changes more of $name than it should."
        }
    }

    # The second group is a copy of the first one, apart from what is its own, so a change of the one
    # is not forgotten in the other.
    $pairs = @(
        @{ First = "game-service"; Second = "game-service-group-2" }
        @{ First = "migrate"; Second = "migrate-group-2" }
        @{ First = "simulation-worker"; Second = "simulation-worker-group-2" }
        @{ First = "directory-init"; Second = "group-2-init" }
    )
    $ownSettings = '^(ConnectionStrings__Postgres|AllowedHosts|Directory__(Secret|ShardGroupId)|ServiceAuthentication__SimulationWorkers__.*|Simulation__Topology__.*|SimulationWorker__(SimulationWorkerId|ShardId|GameServiceBaseUrl|GameServiceSecret|AdvertisedUdpPort)|(DIRECTORY|GROUP_2)_DB_PASSWORD)$'
    $ownProperties = @("depends_on", "ports", "volumes", "entrypoint")
    foreach ($pair in $pairs) {
        if ((Get-RenderedShape $one.services.($pair.First) $ownProperties $ownSettings) -cne (Get-RenderedShape $two.services.($pair.Second) $ownProperties $ownSettings)) {
            Add-Problem "$($pair.Second) does not have the shape and the settings of $($pair.First)."
        }
    }

    # A Shard belongs to one group, and the worker runs one of its own group.
    $topology = $two.services.'game-service-group-2'.environment
    $shardIds = @($topology.PSObject.Properties | Where-Object { $_.Name -match '^Simulation__Topology__Shards__\d+__Id$' } | ForEach-Object { "$($_.Value)" })
    if ($shardIds.Count -ne 2 -or @($shardIds | Where-Object { $_ -notlike "group-2-*" }).Count -gt 0) { Add-Problem "GameService of group-2 does not name both Shards of the default topology as its own: $($shardIds -join ', ')." }
    if ($shardIds -notcontains $two.services.'simulation-worker-group-2'.environment.SimulationWorker__ShardId) { Add-Problem "The worker of group-2 runs a Shard that its group does not have." }

    # The proxy reads the route of the second group, and a stack with one group has no such file.
    $mounts = @($two.services.proxy.volumes | Where-Object { "$($_.target)" -like "/etc/caddy/groups*" })
    if ($mounts.Count -ne 1 -or $mounts[0].target -ne "/etc/caddy/groups/group-2.caddy" -or $mounts[0].read_only -ne $true -or
        "$($mounts[0].source)" -notmatch '[\\/]deploy[\\/]caddy[\\/]group-2\.caddy$') { Add-Problem "The proxy does not get deploy/caddy/group-2.caddy, and nothing else, read-only as a further group." }
    if (@($one.services.proxy.volumes | Where-Object { "$($_.target)" -like "/etc/caddy/groups*" }).Count -gt 0) { Add-Problem "The proxy of a stack with one Shard Group has the route of a further one." }
}

Write-Host "== Compose file with two SocialService instances"
$twoSocial = Test-RenderedStack 1 2
$null = Test-RenderedStack 2 2
if ($one -and $twoSocial) {
    foreach ($property in $one.services.PSObject.Properties) {
        $properties = if ($property.Name -eq "proxy") { @("environment") } else { @() }
        if ((Get-RenderedShape $property.Value $properties '^$') -cne (Get-RenderedShape $twoSocial.services.($property.Name) $properties '^$')) {
            Add-Problem "The overlay of the second SocialService instance changes more of $($property.Name) than it should."
        }
    }
}

# The routes of the proxy, line by line without comments. The smoke test asks the running proxy.
Write-Host "== Proxy"
function Get-CaddyLines([string]$Path) {
    @(Get-Content -LiteralPath (Join-Path $repositoryRoot $Path) | ForEach-Object { ($_ -replace '(^|\s)#.*$', '').Trim() } | Where-Object { $_ }) -join "`n"
}

function Get-GroupRoute([string]$Id, [string]$Upstreams) {
    @(
        "handle /groups/$Id/* {"
        "route {"
        "uri strip_prefix /groups/$Id"
        "respond @internal 404"
        "import service $Upstreams"
        "}"
        "}"
    ) -join "`n"
}

function Get-Upstreams($Config, [string]$Pattern) {
    @($Config.services.PSObject.Properties.Name | Where-Object { $_ -match $Pattern } | Sort-Object | ForEach-Object { "${_}:8080" }) -join " "
}

if ($two) {
    $caddyfile = Get-CaddyLines "deploy/Caddyfile"
    $routes = @(
        "@internal path /internal /internal/*"
        "route {"
        "respond @internal 404"
        (Get-GroupRoute "group-1" (Get-Upstreams $two '^game-service(-\d+)?$'))
        "import /etc/caddy/groups/*.caddy"
        "handle /social {"
        'reverse_proxy {$SOCIAL_SERVICES:social-service:8080} {'
        "lb_policy least_conn"
        "lb_try_duration 5s"
        "lb_try_interval 100ms"
        "fail_duration 3s"
        "max_fails 1"
        "health_uri /health/ready"
        "health_interval 3s"
        "health_timeout 2s"
        "health_status 2xx"
        "transport http {"
        "dial_timeout 1s"
        "response_header_timeout 10s"
        "}"
        "}"
        "}"
        "handle {"
        "import service $(Get-Upstreams $two '^directory-service(-\d+)?$')"
        "}"
        "}"
    ) -join "`n"
    if (-not $caddyfile.Contains($routes)) { Add-Problem "The routes of deploy/Caddyfile are not the checked ones: 404 for /internal before anything is forwarded, the group's requests without their prefix and checked again to every GameService, the files of further groups, new social connections to the SocialService with the fewest, and the rest to every DirectoryService." }
    if ([regex]::Matches($caddyfile, '(?m)^(reverse_proxy|import|php_fastcgi)\s').Count -ne 5) { Add-Problem "deploy/Caddyfile forwards somewhere outside its checked routes." }
    if (-not $caddyfile.Contains("(service) {`nreverse_proxy {args[:]} {")) { Add-Problem "The two services must share the proxy's policy, retries, health check and timeouts." }
    if ((Get-CaddyLines "deploy/caddy/group-2.caddy") -cne (Get-GroupRoute "group-2" (Get-Upstreams $two '^game-service-group-2(-\d+)?$'))) { Add-Problem "deploy/caddy/group-2.caddy is not the route of group-1 with the prefix and every GameService of group-2." }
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

# SHARD_GROUPS in the environment file gives the stack its second Shard Group: only then it has the
# secrets, the services and the Compose file of it, and from then on in every call.
try {
    New-DeployEnvFile
    if ((Get-DeployShardGroups) -ne 1 -or (Get-DeployComposeArguments -Telemetry) -match "second-group") { Add-Problem "A new environment file gives the stack a second Shard Group." }
    foreach ($name in $secondDummy.Keys) {
        if (Get-DeployEnvFileValue $name) { Add-Problem "A stack with one Shard Group gets $name." }
    }

    $before = [IO.File]::ReadAllText($temporary)
    $output = @(Add-DeploySecondGroup) + @(Add-DeployMissingSecrets)
    if ($output.Count -gt 0) { Add-Problem "Adding the second Shard Group prints something." }
    if (-not [IO.File]::ReadAllText($temporary).StartsWith($before)) { Add-Problem "Adding the second Shard Group changes what the environment file has." }
    $made = @($secondDummy.Keys | ForEach-Object { "$(Get-DeployEnvFileValue $_)" })
    if (@($made | Where-Object { $_ -notmatch '^[0-9a-f]{32,}$' }).Count -gt 0 -or @($made | Select-Object -Unique).Count -ne $made.Count) { Add-Problem "The second Shard Group does not get distinct random secrets." }
    $after = [IO.File]::ReadAllText($temporary)
    Add-DeploySecondGroup
    Add-DeployMissingSecrets
    if ([IO.File]::ReadAllText($temporary) -cne $after) { Add-Problem "A second start changes the environment file of a stack with two Shard Groups." }

    $plain = @(Get-DeployComposeArguments)
    $exporting = @(Get-DeployComposeArguments -Telemetry)
    if ($plain -notcontains $script:DeploySecondGroupFile -or $exporting -notcontains $script:DeploySecondGroupFile) { Add-Problem "A Compose call of the scripts leaves out the second Shard Group." }
    if ($plain -contains $script:DeploySecondGroupTelemetryFile -or $exporting -notcontains $script:DeploySecondGroupTelemetryFile) { Add-Problem "The second Shard Group does not export exactly when the stack does." }
    $answers = @(0, 1, 2 | ForEach-Object { Test-DeployShardGroups $_ 6>$null })
    if (($answers -join ",") -ne "True,False,True") { Add-Problem "A stack with two Shard Groups must refuse to become one with one group, and nothing else." }

    # The second SocialService instance comes and goes, and nothing else of the file with it.
    $before = Get-Content -LiteralPath $temporary
    if ((Get-DeploySocialServices) -ne 1 -or $plain -contains $script:DeploySecondSocialFile) { Add-Problem "A stack has a second SocialService instance without being asked for it." }
    Set-DeploySocialServices 2
    $with = @(Get-DeployComposeArguments)
    if ((Get-DeploySocialServices) -ne 2 -or [array]::IndexOf($with, $script:DeploySecondSocialFile) -lt 0 -or [array]::IndexOf($with, $script:DeploySecondSocialFile) -gt [array]::IndexOf($with, $script:DeploySecondGroupFile)) { Add-Problem "A Compose call of the scripts leaves out the second SocialService instance, or adds it after the second Shard Group." }
    Set-DeploySocialServices 1
    if (@(Get-DeployComposeArguments) -contains $script:DeploySecondSocialFile) { Add-Problem "The scripts keep a second SocialService instance that the stack gave up." }
    if ((@(Get-Content -LiteralPath $temporary | Where-Object { $_ -ne "SOCIAL_INSTANCES=1" }) -join "`n") -cne ($before -join "`n")) { Add-Problem "Changing the number of SocialService instances changes something else in the environment file." }

    [IO.File]::AppendAllText($temporary, "SHARD_GROUPS=3`n")
    $refused = $false
    try { $null = Get-DeployComposeArguments } catch { $refused = $true }
    if (-not $refused) { Add-Problem "The scripts accept a number of Shard Groups that the stack cannot have." }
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
