# No stack or Unity installation needed.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../PullRequestCommon.ps1"
. "$PSScriptRoot/ReleaseImpact.ps1"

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
    @('src/Shared/WorldData/Runtime/Reader.cs', 'Server Client', 'GameService SocialService SimulationWorker'),
    @('src/Server/GameService/AccountContracts.cs', 'Server Review', 'GameService'),
    @('src/Server/GameService.Placement/JoinVersionCheck.cs', 'Server Review', 'GameService'),
    @('src/Server/GameService.Platform/Hosting/Host.cs', 'Server', 'GameService SocialService'),
    @('src/Server/SocialService/SocialSchema.cs', 'Server Database', 'SocialService'),
    @('src/Server/SocialService/SocialSocket.cs', 'Server Review', 'SocialService'),
    @('src/Server/Common/SocialContracts.cs', 'Server Review', 'GameService SocialService'),
    @('src/Server/Common/Contracts/ServiceContract.cs', 'Server Review', 'GameService SimulationWorker'),
    @('src/Server/Common/ChatText.cs', 'Server', 'SocialService SimulationWorker'),
    @('src/Server/Common/Health/ServiceHealth.cs', 'Server', 'GameService SocialService SimulationWorker'),
    @('src/Server/Telemetry/ServerTelemetry.cs', 'Server', 'GameService SimulationWorker'),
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
        !($lines -match '^GameService +No change detected') -or !($lines -match '^SimulationWorker +No change detected') -or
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
    Write-Fixture 'src/Client/Assets/Scripts/UI.cs' 'player'
    Save-Fixture
    Write-Fixture 'src/Server/SimulationWorker/Loot.cs' 'worker'
    Save-Fixture
    if ((Get-ReleaseImpact 'HEAD^' HEAD).Decision -ne 'SERVER ONLY') { throw 'Expected a server update.' }
    $both = Get-ReleaseImpact $published HEAD
    if (($both.Services -join ' ') -cne 'GameService SimulationWorker') { throw 'Lost a service across commits.' }
    if (!$both.Client -or !$both.Server -or !$both.Assets -or $both.Decision -ne 'BUILD A NEW CLIENT') {
        throw 'A later server change hid a client build.'
    }
    Invoke-Git mv src/Client/Assets/Scripts/UI.cs docs.txt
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
}
finally {
    Pop-Location
    Remove-Item -LiteralPath $root -Recurse -Force
}
Write-Host 'Release impact checks passed.'
