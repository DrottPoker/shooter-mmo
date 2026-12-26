# Starts the production-like stack of deploy/docker-compose.production-like.yml: DirectoryService,
# GameService, SocialService and a SimulationWorker in the Production environment behind a TLS
# proxy, with PostgreSQL and Redis. It
# makes deploy/stack.env with random secrets when the file is missing, builds the images,
# starts the containers, waits until every service is healthy, and prints where the stack
# listens. The stack is never a deployment: it runs on this machine only, and nothing here
# assumes a real host.
#
# -ShardGroups 2 gives the stack a second Shard Group, with a database, secrets, a GameService process
# and a worker of its own, and writes that to deploy/stack.env. The stack keeps it from then on, also
# when a later start does not name it, because characters live there.
#
# -SocialServices 2 gives the stack a second SocialService instance on the same database, and
# -SocialServices 1 takes it away again. The stack keeps the number, also when a later start does not name it.
#
# -BuildOnly stamps and builds images without starting services.
# -NoBuild uses the images that are already built. -Telemetry adds the overlay that exports to the
# monitoring stack, which must run first. -TimeoutSeconds is how long the start may take to be
# healthy. Run tools/Stop-DeployStack.ps1 to stop it. docs/LOCAL_DEVELOPMENT.md describes it.
param(
    [switch]$NoBuild,
    [switch]$Telemetry,
    [int]$TimeoutSeconds = 300,
    [switch]$BuildOnly,
    # 0 goes on with what the stack has, which is one group at its first start.
    [ValidateRange(0, 2)]
    [int]$ShardGroups = 0,
    # 0 goes on with what the stack has, which is one instance at its first start.
    [ValidateRange(0, 2)]
    [int]$SocialServices = 0
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "DeployStackCommon.ps1")
. (Join-Path $PSScriptRoot "ci/ReleaseVersions.ps1")

if ($NoBuild -and $BuildOnly) { throw 'Choose either -BuildOnly or -NoBuild.' }

if (-not (Test-DeployDocker)) {
    Write-DeployStep "Docker Compose is not available. Start Docker Desktop, or install the Compose plugin."
    exit 2
}

function Build-DeployImages {
    $revision = Get-CleanReleaseCommit $script:DeployRoot
    Write-DeployStep "Building DirectoryService, GameService, SocialService and SimulationWorker images from $revision."
    if ((Invoke-DeployCompose @("build", "--build-arg", "RELEASE_REVISION=$revision") -Telemetry:$Telemetry) -ne 0) {
        throw 'The image build failed.'
    }
    if ($revision -cne (Get-CleanReleaseCommit $script:DeployRoot)) {
        throw 'Source changed during the image build. Rebuild before starting the stack.'
    }
}
if ($BuildOnly) {
    Build-DeployImages
    exit 0
}

if (-not (Test-DeployShardGroups $ShardGroups)) {
    exit 1
}

if (-not (Test-Path -LiteralPath $script:DeployEnvFile)) {
    New-DeployEnvFile
    Write-DeployStep "Made deploy/stack.env with random secrets. Git ignores it, and nothing prints it."
}

if ($ShardGroups -eq 2) {
    Add-DeploySecondGroup
}

if ($SocialServices -eq 1 -and (Get-DeploySocialServices) -eq 2) {
    # While the calls still know it. Its players connect to the other one.
    if ((Invoke-DeployCompose @("rm", "--stop", "--force", $script:DeploySecondSocialService) -Telemetry:$Telemetry) -ne 0) {
        Write-DeployStep "The second SocialService instance could not be removed."
        exit 1
    }
}

if ($SocialServices) {
    Set-DeploySocialServices $SocialServices
}

Add-DeployMissingSecrets
$hasSecondGroup = (Get-DeployShardGroups) -eq 2

# A port that another program holds stops the start with Docker's own message, so say it first. A
# stack that already runs holds its own ports.
$endpoints = Get-DeployEndpoints
$running = @(Get-DeployContainers -Telemetry:$Telemetry | Where-Object { $_.State -eq "running" })
if ($running.Count -eq 0) {
    if (-not (Test-DeployPortFree $endpoints.Bind $endpoints.HttpsPort "tcp")) {
        Write-DeployStep "TCP port $($endpoints.HttpsPort) on $($endpoints.Bind) is in use. Set PROXY_HTTPS_PORT to another port."
        exit 1
    }

    if (-not (Test-DeployPortFree $endpoints.Bind $endpoints.UdpPort "udp")) {
        Write-DeployStep "UDP port $($endpoints.UdpPort) on $($endpoints.Bind) is in use. Set WORKER_UDP_PORT to another port."
        exit 1
    }
}

# The second group can be new in a stack that runs already.
if ($hasSecondGroup -and "simulation-worker-group-2" -notin @($running | ForEach-Object { $_.Service }) -and
    -not (Test-DeployPortFree $endpoints.Bind $endpoints.SecondUdpPort "udp")) {
    Write-DeployStep "UDP port $($endpoints.SecondUdpPort) on $($endpoints.Bind) is in use. Set WORKER_2_UDP_PORT to another port."
    exit 1
}

$watch = [Diagnostics.Stopwatch]::StartNew()
if (-not $NoBuild) {
    Build-DeployImages

    Write-DeployStep ("Built in {0:N0} s." -f $watch.Elapsed.TotalSeconds)
}

Write-DeployStep "Starting the stack."
$upArguments = @("up", "-d", "--no-build", "--wait", "--wait-timeout", "$TimeoutSeconds")
if ((Invoke-DeployCompose $upArguments -Telemetry:$Telemetry) -ne 0) {
    Write-DeployStep "The stack did not become healthy."
    foreach ($container in @(Get-DeployContainers -Telemetry:$Telemetry)) {
        Write-DeployStep (("  $($container.Service): $($container.State) $($container.Health)").TrimEnd())
        if ($container.State -ne "running" -or $container.Health -eq "unhealthy") {
            Write-DeployLogTail $container.Service 30 -Telemetry:$Telemetry
        }
    }

    exit 1
}

if (-not (Wait-DeployStackHealthy -TimeoutSeconds 60 -Telemetry:$Telemetry)) {
    exit 1
}

$ca = Export-DeployCaCertificate -Telemetry:$Telemetry
Write-DeployStep ("The stack is healthy after {0:N0} s." -f $watch.Elapsed.TotalSeconds)
Write-Host ""
Write-Host "The game, through the TLS proxy:     $($endpoints.Url)"
Write-Host "Realtime, UDP:                       $($endpoints.Worker) (the address that the worker advertises)"
if ($hasSecondGroup) {
    Write-Host "Realtime, UDP, second Shard Group:   $($endpoints.SecondWorker)"
}

if ($ca) {
    Write-Host "Certificate authority to trust:      $ca"
}
else {
    Write-Host "The certificate authority could not be copied out of the proxy; see docs/DEPLOYMENT.md."
}

Write-Host "PostgreSQL and Redis publish no port: they are reachable inside the stack only."
Write-Host "Smoke test:  tools/Test-DeployStack.ps1     Stop:  tools/Stop-DeployStack.ps1"
exit 0
