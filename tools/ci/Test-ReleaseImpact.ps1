# No stack or Unity installation needed.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../PullRequestCommon.ps1"
. "$PSScriptRoot/ReleaseImpact.ps1"
. "$PSScriptRoot/ReleaseVersions.ps1"

foreach ($case in @(
    @('docs/guide.txt', 'None'),
    @('src/Client/Assets/Tests/EditMode/Foo.cs', 'None'),
    @('src/Client/Assets/Scripts/UI/Window.cs', 'Client'),
    @('src/Client/Assets/Content/Items/Code.cs', 'Client'),
    @('src/Client/Assets/Content/Config/ClientConfig.asset', 'Client'),
    @('src/Client/Assets/Scenes/LoginMenu.unity', 'Client'),
    @('src/Client/Assets/Scenes/DevelopmentWorld2.unity', 'Server Assets', 'GameService'),
    @('src/Client/Assets/Content/Items/Icons/item.png', 'Server Assets', 'GameService'),
    @('src/Client/Assets/Art/Models/model.fbx', 'Server Assets Review', 'GameService'),
    @('src/Shared/WorldData/Generated/WorldCollision/one/chunk.bytes', 'Server Assets', 'GameService SimulationWorker'),
    @('src/Shared/WorldData/Generated/Abilities/core.ability-catalog.json', 'Server', 'GameService SimulationWorker'),
    @('src/Shared/GameProtocol/Schema~/realtime-protocol.json', 'Server Client', 'GameService SimulationWorker'),
    @('src/Shared/GameSimulation/Runtime/Movement.cs', 'Server Client', 'SimulationWorker'),
    @('src/Shared/WorldData/Runtime/Reader.cs', 'Server Client', 'DirectoryService GameService SocialService SimulationWorker'),
    @('src/Server/GameService/AccountContracts.cs', 'Server Review', 'GameService'),
    @('src/Server/GameService.Placement/JoinVersionCheck.cs', 'Server Review', 'GameService'),
    @('src/Server/GameService.Platform/Hosting/Host.cs', 'Server', 'DirectoryService GameService SocialService'),
    @('src/Server/DirectoryService/Program.cs', 'Server', 'DirectoryService'),
    @('src/Server/DirectoryService/ContentManifestOfOldClients.cs', 'Server Review', 'DirectoryService'),
    @('src/Server/DirectoryService/Database/Migrations/DirectoryImportMigration.cs', 'Server Database', 'DirectoryService'),
    @('src/Server/GameService.Accounts/Moves/Move.cs', 'Server', 'DirectoryService'),
    @('src/Server/GameService.Accounts/Persistence/DirectoryBaselineMigration.cs', 'Server Database', 'DirectoryService'),
    @('src/Server/GameService.Accounts.Calls/Calls.cs', 'Server Review', 'DirectoryService GameService'),
    @('src/Server/GameService.Accounts.Contracts/IGroupPlays.cs', 'Server Review', 'DirectoryService GameService'),
    @('src/Server/GameService/Database/Migrations/AccountPlayMigration.cs', 'Server Database', 'GameService'),
    @('deploy/provision-directory.sql', 'Server Database Review', 'DirectoryService'),
    @('deploy/provision-group-2.sql', 'Server Database Review', 'GameService'),
    @('deploy/provision-social.sql', 'Server Database Review', 'SocialService'),
    @('src/Server/SocialService/DirectoryGateway.cs', 'Server Review', 'SocialService'),
    @('src/Server/SocialService/SocialSchema.cs', 'Server Database', 'SocialService'),
    @('src/Server/SocialService/SocialSocket.cs', 'Server Review', 'SocialService'),
    @('src/Server/Common/SocialContracts.cs', 'Server Review', 'DirectoryService SocialService'),
    @('src/Server/Common/Contracts/ServiceContract.cs', 'Server Review', 'DirectoryService GameService SimulationWorker'),
    @('src/Server/Common/Items/ItemCatalogFileLoader.cs', 'Server', 'GameService SimulationWorker'),
    @('src/Server/Common/ChatText.cs', 'Server', 'SocialService SimulationWorker'),
    @('src/Server/Common/Health/ServiceHealth.cs', 'Server', 'DirectoryService GameService SocialService SimulationWorker'),
    @('src/Server/Telemetry/ServerTelemetry.cs', 'Server', 'DirectoryService GameService SimulationWorker'),
    @('deploy/Dockerfile', 'Server', 'DirectoryService GameService SocialService SimulationWorker'),
    @('Mmorpg.slnx', 'None'),
    @('content/items/definitions/item.json', 'Server', 'GameService SimulationWorker'),
    @('content/characters/appearance.json', 'Server', 'GameService SimulationWorker'),
    @('content/text/ui.json', 'Server', 'GameService'),
    @('content/progression/progression-rules.json', 'Server', 'GameService'),
    @('content/combat/combat-rules.json', 'Server', 'SimulationWorker'),
    @('content/worlds/one/actor-spawns.json', 'Server', 'SimulationWorker'),
    @('deploy/docker-compose.production-like.yml', 'Server Review'),
    @('src/Server/Unmapped/Program.cs', 'Server Review'),
    @('new-system/unknown', 'Review')
)) {
    $actions, $reason, $targets = Get-ReleaseRule $case[0]
    if ($actions -cne $case[1] -or $targets -cne $case[2]) {
        throw "Unexpected release rule for $($case[0]) - $actions ($targets)"
    }
}

function Write-Fixture([string]$Path, [string]$Value) {
    $file = Join-Path $root $Path
    $null = [IO.Directory]::CreateDirectory((Split-Path $file -Parent))
    [IO.File]::WriteAllText($file, $Value)
}

function Save-Fixture {
    Invoke-Git add -A
    Invoke-Git -c user.name=Tests -c user.email=tests@example.invalid commit --quiet --no-gpg-sign -m Snapshot
}

function Test-ImageVersions {
    function Invoke-NativeCommand($File, $Arguments) {
        if ($File -ne 'docker') { throw 'Expected a Docker command.' }
        $lines = switch ($Arguments[0]) {
            'ps' {
                if ($Arguments -contains 'label=com.docker.compose.service=game-service') { 'container-id' }
                if ($Arguments -contains 'label=com.docker.compose.service=social-service') { 'one'; 'two' }
            }
            'container' {
                if ($Arguments[-1] -ne 'container-id') { throw 'Expected the running container id.' }
                'true sha256:' + ('a' * 64)
            }
            'image' {
                if ($Arguments[-1] -ne ('sha256:' + ('a' * 64))) { throw 'Expected an immutable image id.' }
                @{ 'org.opencontainers.image.revision' = 'b' * 40 } | ConvertTo-Json -Compress
            }
            default { throw 'Unexpected Docker command.' }
        }
        [pscustomobject]@{ ExitCode = 0; Output = @($lines | Where-Object { $_ }) }
    }
    $versions = @(Get-DeployVersions 'sample')
    if ($versions[2].Version -cne ('b' * 40) -or $versions[3].Version -ne 'offline' -or
        $versions[4].Version -ne 'unknown') { throw 'Image, ambiguous service or stopped container misidentified.' }
    if (($versions.Name -join ' ') -cne 'DirectoryService DirectoryService-2 GameService GameService-2 SocialService SimulationWorker' -or
        $versions[1].Component -cne 'DirectoryService' -or $versions[3].Component -cne 'GameService') {
        throw 'Each process of a service needs a row of its own.'
    }
}

Test-ImageVersions
function Test-ProcessVersions {
    $now = [datetime]::UtcNow
    $stamp = 'a' * 40
    function Get-Item {
        @{ LastWriteTimeUtc = $now.AddMinutes(-1); VersionInfo = @{ ProductVersion = "1.0.0+$stamp" } }
    }
    $service = @{ Exe = 'service.exe' }
    $running = @{ StartTime = $now }
    $record = @{ Revision = $stamp }
    if ((Get-LocalReleaseVersion $service $running $record) -ne $stamp -or
        (Get-LocalReleaseVersion $service $running @{}) -ne "unverified-$stamp" -or
        (Get-LocalReleaseVersion $service @{ StartTime = $now.AddMinutes(-5) } $record) -ne 'unknown') {
        throw 'Incorrect process version for a stamped, legacy or replaced assembly.'
    }
}
Test-ProcessVersions
$root = Join-Path ([IO.Path]::GetTempPath()) "release-impact-$([guid]::NewGuid().ToString('N'))"
$null = [IO.Directory]::CreateDirectory($root)
Push-Location $root
try {
    Invoke-Git init --quiet
    Invoke-Git config core.autocrlf false
    $table = 'src/Shared/WorldData/Generated/Text/en/ui.text-table.json'
    Write-Fixture $table "{`n`"formatVersion`": 1,`n`"key`": `"old`"`n}"
    Save-Fixture
    $published = Invoke-Git rev-parse HEAD
    $empty = Get-ReleaseImpact HEAD HEAD
    if ($empty.Decision -ne 'NO GAME UPDATE' -or $empty.Reasons.Count -or $empty.Services.Count) {
        throw 'Empty diff misreported.'
    }
    Write-Fixture 'src/Server/SocialService/SocialHub.cs' 'hub'
    Write-Fixture 'src/Server/SocialService/SocialStore.cs' 'store'
    Save-Fixture
    $social = Get-ReleaseImpact 'HEAD^' HEAD
    $lines = Format-ReleaseImpact $social
    if (!$social.Server -or ($social.Services -join ' ') -cne 'SocialService' -or
        $lines[0] -cne 'Release impact - SERVER ONLY - SocialService' -or
        !($lines -match '^GameService +No change detected') -or !($lines -match '^DirectoryService +No change detected') -or !($lines -match '^SimulationWorker +No change detected') -or
        !($lines -match 'Stop Social.*Start Social')) { throw 'Expected isolated social maintenance.' }
    Write-Fixture 'src/Server/NewService/Program.cs' 'new'
    Save-Fixture
    $unknown = Get-ReleaseImpact $published HEAD
    if (!$unknown.Review -or ((Format-ReleaseImpact $unknown) -match 'Stop Social')) {
        throw 'An unknown service allowed isolated maintenance.'
    }
    Write-Fixture 'src/Server/SocialService/SocialHub.cs' 'updated'
    Write-Fixture 'src/Server/SimulationWorker/World.cs' 'world'
    Save-Fixture
    $mixed = Format-ReleaseImpact (Get-ReleaseImpact 'HEAD^' HEAD)
    if (!($mixed -match '^\[SocialService\]') -or !($mixed -match '^\[SimulationWorker\]') -or
        ($mixed -match 'Stop Social')) { throw 'Mixed service reasons or maintenance advice are incorrect.' }
    $published = Invoke-Git rev-parse HEAD
    Write-Fixture 'src/Client/Assets/Content/Items/Icons/iron sword.png' 'icon'
    Save-Fixture
    $assets = Get-ReleaseImpact 'HEAD^' HEAD
    if ($assets.Decision -ne 'PUBLISH ASSETS AND UPDATE SERVER' -or $assets.Client -or !$assets.Server) {
        throw 'A compatible asset should ship separately.'
    }
    Write-Fixture 'src/Server/GameService/Maintenance.cs' 'code'
    Save-Fixture
    if (!((Format-ReleaseImpact (Get-ReleaseImpact 'HEAD^' HEAD)) -match 'one at a time')) {
        throw 'GameService code alone can be replaced one process at a time.'
    }
    Write-Fixture 'src/Server/DirectoryService/Maintenance.cs' 'code'
    Save-Fixture
    if (!((Format-ReleaseImpact (Get-ReleaseImpact 'HEAD^' HEAD)) -match '^Replace the DirectoryService processes one at a time') -or
        !((Format-ReleaseImpact (Get-ReleaseImpact 'HEAD~2' HEAD)) -match '^Replace the DirectoryService and GameService processes one at a time')) {
        throw 'DirectoryService can be replaced one process at a time, alone and with GameService.'
    }
    Write-Fixture 'src/Server/Common/Items/Rules.cs' 'shared'
    Save-Fixture
    $together = Format-ReleaseImpact (Get-ReleaseImpact 'HEAD~3' HEAD)
    if (($together -match 'one at a time') -or !($together -match 'Stop the workers and every DirectoryService and GameService process')) {
        throw 'A change that the workers share needs everything stopped.'
    }
    Write-Fixture 'src/Client/Assets/Scripts/UI.cs' 'player'
    Save-Fixture
    Write-Fixture 'src/Server/SimulationWorker/Loot.cs' 'worker'
    Save-Fixture
    if ((Get-ReleaseImpact 'HEAD^' HEAD).Decision -ne 'SERVER ONLY') { throw 'Expected a server update.' }
    $both = Get-ReleaseImpact $published HEAD
    if (($both.Services -join ' ') -cne 'DirectoryService GameService SimulationWorker') { throw 'Lost a service across commits.' }
    if (!$both.Client -or !$both.Server -or !$both.Assets -or $both.Decision -ne 'BUILD A NEW CLIENT') {
        throw 'A later server change hid a client build.'
    }
    $current = Get-CleanReleaseCommit $root
    if ($current -cne $both.Head) { throw 'Clean build stamp does not match HEAD.' }
    $live = Get-RunningReleaseImpact @(
        @{ Name = 'GameService'; Component = 'GameService'; Version = $current }
        @{ Name = 'SocialService'; Component = 'SocialService'; Version = $published }
        @{ Name = 'SimulationWorker'; Component = 'SimulationWorker'; Version = $published }
        @{ Name = 'StressArena'; Component = 'SimulationWorker'; Version = $current }
        @{ Name = 'Client'; Component = 'Client'; Version = $published }
    ) HEAD Local local
    if ($live.Review -or ($live.Versions.Action -join ',') -cne
        'No change detected,No change detected,UPDATE,No change detected,BUILD CLIENT') {
        throw 'Check each component against its own version, including both workers.'
    }
    foreach ($missing in 'unknown', 'offline', 'unpublished', 'invalid', "unverified-$current", ('f' * 40)) {
        $missingReport = Get-RunningReleaseImpact @(
            @{ Name = 'SocialService'; Component = 'SocialService'; Version = $missing }
        ) HEAD Local local
        if (!$missingReport.Review -or $missingReport.Versions[0].Action -ne 'REVIEW') {
            throw 'An unknown or unverified component was treated as current.'
        }
    }
    Invoke-Git mv src/Client/Assets/Scripts/UI.cs docs.txt
    if ((Get-CleanReleaseCommit $root) -ne 'unknown') { throw 'Stamped a dirty build.' }
    $dirtyReport = Get-RunningReleaseImpact @(
        @{ Name = 'SocialService'; Component = 'SocialService'; Version = $current }
    ) HEAD Local local -Dirty
    if (!$dirtyReport.Review -or !$dirtyReport.Dirty) { throw 'Omitted dirty candidate warning.' }
    Write-Fixture 'src/Server/GameService/Persistence/ItemsMigration.cs' 'schema'
    Save-Fixture
    $move = Get-ReleaseImpact 'HEAD^' HEAD
    if (!$move.Client -or !$move.Review -or !$move.Database -or !$move.Server) {
        throw 'Lost a deletion, an unknown destination or a migration.'
    }
    Write-Fixture $table "{`n`"formatVersion`": 1`n}"
    Save-Fixture
    if ((Get-ReleaseImpact 'HEAD^' HEAD).Decision -ne 'REVIEW BEFORE RELEASE') { throw 'Lost a text key.' }
    Write-Fixture $table "{`n`"formatVersion`": 2`n}"
    Write-Fixture 'content/worlds/one/collision.json' 'collision'
    Save-Fixture
    $format = Get-ReleaseImpact 'HEAD^' HEAD
    if (!$format.Client -or !$format.Assets -or !$format.Server) { throw 'Lost a format or collision change.' }
    $entry = $format.Reasons | Where-Object Path -eq $table
    if (($entry.Services -join ' ') -cne 'GameService') { throw 'Format override lost the text service.' }
    if (!(Format-ReleaseImpact $format | Select-String 'Client +REQUIRED')) { throw 'Missing client decision.' }

    $source = Join-Path $root 'player'
    $channel = Join-Path $root 'published'
    Write-Fixture 'player/MMORPG.exe' 'player'
    Write-Fixture 'player/MMORPG_Data/test.dat' 'data'
    Write-Fixture 'player/debug/test.txt' 'debug'
    if ((Get-PublishedVersion $channel local) -ne 'unpublished') { throw 'A build was mistaken for a release.' }
    $old = Publish-ClientPackage $source $channel local $published '^debug$'
    $zip = [IO.Compression.ZipFile]::OpenRead($old)
    try {
        if (!$zip.GetEntry('MMORPG.exe') -or !$zip.GetEntry('MMORPG_Data/test.dat') -or $zip.Entries.Count -ne 2) {
            throw 'Unexpected player archive contents.'
        }
    }
    finally { $zip.Dispose() }
    if ((Get-PublishedVersion $channel local) -cne $published -or (Get-PublishedVersion $channel other) -ne 'invalid') {
        throw 'Unexpected client version or environment.'
    }
    $new = Publish-ClientPackage $source $channel local $current '^debug$'
    if ((Get-PublishedVersion $channel local) -cne $current -or !(Test-Path -LiteralPath $old)) {
        throw 'Publication did not advance or lost the prior package.'
    }
    [IO.File]::AppendAllText($new, 'corruption')
    if ((Get-PublishedVersion $channel local) -ne 'invalid') { throw 'Accepted a corrupt player archive.' }
}
finally {
    Pop-Location
    Remove-Item -LiteralPath $root -Recurse -Force
}
Write-Host 'Release impact checks passed.'
