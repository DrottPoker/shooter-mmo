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
    @('src/Client/Assets/Scenes/DevelopmentWorld2.unity', 'Server Assets'),
    @('src/Client/Assets/Content/Items/Icons/item.png', 'Server Assets'),
    @('src/Client/Assets/Art/Models/model.fbx', 'Server Assets Review'),
    @('src/Shared/WorldData/Generated/WorldCollision/one/chunk.bytes', 'Server Assets'),
    @('src/Shared/WorldData/Generated/Abilities/core.ability-catalog.json', 'Server'),
    @('src/Shared/GameProtocol/Schema~/realtime-protocol.json', 'Server Client'),
    @('src/Shared/GameSimulation/Runtime/Movement.cs', 'Server Client'),
    @('src/Shared/WorldData/Runtime/Reader.cs', 'Server Client'),
    @('src/Server/GameService/AccountContracts.cs', 'Server Review'),
    @('src/Server/GameService.Placement/JoinVersionCheck.cs', 'Server Review'),
    @('src/Server/SocialService/SocialSchema.cs', 'Server Database'),
    @('content/items/definitions/item.json', 'Server'),
    @('content/worlds/one/actor-spawns.json', 'Server'),
    @('new-system/unknown', 'Review')
)) {
    $actual = (Get-ReleaseRule $case[0])[0]
    if ($actual -cne $case[1]) { throw "Unexpected actions for $($case[0]) - $actual" }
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
    if ($empty.Decision -ne 'NO GAME UPDATE' -or $empty.Reasons.Count) { throw 'Empty diff misreported.' }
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
    if (!(Format-ReleaseImpact $format | Select-String 'Client +REQUIRED')) { throw 'Missing client decision.' }
}
finally {
    Pop-Location
    Remove-Item -LiteralPath $root -Recurse -Force
}
Write-Host 'Release impact checks passed.'
