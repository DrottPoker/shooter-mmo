# Match shared libraries by their consumers before the host and module folders.
function Get-ServerTargets([string]$Path) {
    switch -CaseSensitive -Regex ($Path) {
        '^src/Server/SocialService/' { return 'SocialService' }
        '^src/Server/(SimulationWorker/|Common/Timing/)|^src/Shared/DotNet/GameSimulation/' {
            return 'SimulationWorker'
        }
        '^src/Server/Common/ChatText\.cs$' { return 'SocialService SimulationWorker' }
        '^src/Server/(GameService\.Platform/|GameService\.Module\.props$|Common/(SocialContracts\.cs$|Networking/(Postgres|Redis)ConnectionString\.cs$))' {
            return 'GameService SocialService'
        }
        '^src/Server/(GameService(\.[^/]+)?/|Common/Progression/)' { return 'GameService' }
        '^src/Server/(Telemetry/|Common/(Abilities|Characters|Contracts|Items|Quests|Worlds)/|Common/Identity/ScopedGuid\.cs$)|^src/Shared/DotNet/GameProtocol/' {
            return 'GameService SimulationWorker'
        }
        '^src/Server/Common/|^src/Shared/DotNet/WorldData/|^deploy/Dockerfile$|^\.dockerignore$' {
            return 'GameService SocialService SimulationWorker'
        }
    }
}

# First match wins. Keep generated data ahead of shared code and player scripts
# ahead of downloadable assets. Review means a path cannot settle compatibility.
function Get-ReleaseRule([string]$Path) {
    switch -CaseSensitive -Regex ($Path) {
        '^(docs/|tests/|\.github/|[^/]+\.md$|content/.+\.md$|src/Client/Assets/Tests(/|\.meta$))' {
            return 'None', 'Documentation, tests or CI'
        }
        '^src/Server/|^src/Shared/DotNet/|^deploy/|^\.dockerignore$' {
            $targets = Get-ServerTargets $Path
            if ($Path -ceq 'deploy/provision-social.sql') {
                return 'Server Database Review', 'Check social database provisioning before deployment', 'SocialService'
            }
            if ($Path -cmatch '(Migration[^/]*\.cs|Schema\.cs|\.sql)$') {
                return 'Server Database', 'Check the migration plan and schema rollout', $targets
            }
            if (!$targets) { return 'Server Review', 'Identify affected services and infrastructure' }
            if ($Path -cmatch '(Contracts?|Endpoints?|Request|Response|JoinVersionCheck|ContentManifest|GameGateway|SocialSocket)[^/]*\.cs$|^src/Server/GameService\.Content/') {
                return 'Server Review', 'Check API compatibility with clients and peer services', $targets
            }
            return 'Server', 'Server code, build or deployment', $targets
        }
        '^content/worlds/[^/]+/(collision\.json|rooms/)|^src/Shared/WorldData/Generated/WorldCollision[/.]' {
            return 'Server Assets', 'Ship the World and matching worker collision together', 'GameService SimulationWorker'
        }
        '^content/worlds/[^/]+/world\.json$' {
            return 'Server Review', 'Check scene references, World bounds and collision', 'GameService SimulationWorker'
        }
        '^content/(text|progression|development)/|^src/Shared/WorldData/Generated/Text[/.]' {
            return 'Server', 'Update text, progression or development data', 'GameService'
        }
        '^content/(items|quests|abilities|characters)/|^src/Shared/WorldData/Generated/(Items|Quests|Abilities)[/.]' {
            return 'Server', 'Keep catalogs and appearance data in sync', 'GameService SimulationWorker'
        }
        '^content/(actors|combat)/|^content/worlds/[^/]+/actor-spawns\.json$|^src/Shared/WorldData/Generated/(Actors|Worlds)[/.]' {
            return 'Server', 'Update actor, combat or spawn data', 'SimulationWorker'
        }
        '^src/Shared/WorldData/Client/|^src/Client/Assets/Content/Config/' {
            return 'Client', 'Client library or local configuration'
        }
        '^src/Shared/WorldData/Editor/|^src/Client/Assets/Editor/|^tools/(Build-Client\.ps1|ProtocolGenerator/|ContentPipeline/|[^/]+Compiler/)' {
            return 'Review', 'Check effects on built or generated output'
        }
        '^src/Shared/GameSimulation/' {
            return 'Server Client', 'Keep player and worker simulation in sync', 'SimulationWorker'
        }
        '^src/Shared/GameProtocol/' {
            return 'Server Client', 'Check protocol support before rollout', 'GameService SimulationWorker'
        }
        '^src/Shared/WorldData/Runtime/' {
            return 'Server Client', 'Shared WorldData library', 'GameService SocialService SimulationWorker'
        }
        '^src/Client/.*\.(cs|asmdef|asmref|dll|shader|shadergraph|hlsl|compute)(\.meta)?$' {
            return 'Client', 'Player code or shader'
        }
        '^src/Client/Assets/(Content/(Audio|Items|Worlds|WorldActors|Bodies|Player)/|Prefabs/(Player|WorldActors|UndergroundRooms)/|Scenes/DevelopmentWorld[0-9]+\.unity(\.meta)?$)' {
            return 'Server Assets', 'Publish compatible assets and pin the release', 'GameService'
        }
        '^src/Client/Assets/(Art|AddressableAssetsData)/' {
            return 'Server Assets Review', 'Check asset dependencies, local references and shader support', 'GameService'
        }
        '^src/Client/' {
            return 'Client', 'Unity player, scenes, packages or build settings'
        }
        '^(tools/|art/|observability/|docker-compose\..*yml$|\.(editorconfig|gitignore|mcp\.json|env\.example)$)' {
            return 'None', 'Development, source art or operations tooling'
        }
        default { return 'Review', 'Unclassified path. Check all release components' }
    }
}

function Get-ReleaseImpact([string]$Base, [string]$Head) {
    $from = Invoke-Git rev-parse --verify --end-of-options "${Base}^{commit}"
    $to = Invoke-Git rev-parse --verify --end-of-options "${Head}^{commit}"
    # Include both sides of moves. Git quotes unusual names, which go to review.
    $paths = @(Invoke-Git diff --no-renames --name-only --ignore-submodules=none $from $to --)
    $reasons = @(foreach ($path in $paths) {
        $actions, $reason, $targets = Get-ReleaseRule $path
        if ($path -cmatch '^src/Shared/WorldData/Generated/(Items|Quests|Abilities|Text)/[a-zA-Z0-9_./-]+\.json$') {
            # Compilers write one property per line. Ignore changes to whitespace and commas.
            $diff = @(Invoke-Git diff --no-renames --no-color --no-ext-diff --no-textconv --no-indent-heuristic -U0 $from $to -- $path)
            $old = ($diff -cmatch '^-\s*"formatVersion"\s*:') -replace '[^0-9]', ''
            $new = ($diff -cmatch '^\+\s*"formatVersion"\s*:') -replace '[^0-9]', ''
            if ("$old" -ne "$new") {
                $actions = 'Server Client'
                $reason = 'Served format declaration changed. Check installed readers'
            }
            elseif ($path -cmatch '/Text/' -and ($diff -cmatch '^-\s*"key"\s*:')) {
                $actions = 'Server Review'
                $reason = 'Check removed text keys against installed clients'
            }
        }
        if (!$targets -and $actions -match '\bServer\b' -and $actions -notmatch '\bReview\b') {
            $actions += ' Review'
        }
        $services = @(if ($targets) { $targets -split ' ' })
        [pscustomobject]@{ Actions = $actions; Reason = $reason; Path = $path; Services = $services }
    })
    $required = @($reasons | ForEach-Object { $_.Actions -split ' ' })
    $decision = if ('Client' -in $required) { 'BUILD A NEW CLIENT' }
        elseif ('Review' -in $required) { 'REVIEW BEFORE RELEASE' }
        elseif ('Assets' -in $required) { 'PUBLISH ASSETS AND UPDATE SERVER' }
        elseif ('Server' -in $required) { 'SERVER ONLY' }
        else { 'NO GAME UPDATE' }
    [pscustomobject]@{
        Base = $from
        Head = $to
        Decision = $decision
        Server = 'Server' -in $required
        Services = @($reasons | ForEach-Object { $_.Services } | Sort-Object -Unique)
        Client = 'Client' -in $required
        Assets = 'Assets' -in $required
        Database = 'Database' -in $required
        Review = 'Review' -in $required
        Reasons = $reasons
    }
}

function Format-ReleaseImpact($Report) {
    $summary = "Release impact - $($Report.Decision)"
    if ($Report.Decision -eq 'SERVER ONLY') { $summary += " - $($Report.Services -join ', ')" }
    $summary
    "$($Report.Base) -> $($Report.Head) ($($Report.Reasons.Count) files)"
    foreach ($component in 'Client', 'GameService', 'SocialService', 'SimulationWorker', 'Assets', 'Database') {
        $state = if ($component -in $Report.Services -or $Report.$component) { 'REQUIRED' }
            elseif ($Report.Review) { 'REVIEW' } else { 'No change detected' }
        $label = if ($component -eq 'Database') { 'Migration check' } else { $component }
        '{0,-18} {1}' -f $label, $state
    }
    if ($Report.Decision -eq 'SERVER ONLY' -and $Report.Services.Count -eq 1 -and $Report.Services[0] -eq 'SocialService') {
        'With compatible contracts, leave GameService and workers running.'
        'For local maintenance run ./tools/LocalStack.ps1 Stop Social then ./tools/LocalStack.ps1 Start Social'
    }
    if ($Report.Review) { 'Resolve all Review items before deciding what to publish.' }
    'Assumes compatible data and API behavior. Verify older clients before rollout.'
    foreach ($group in ($Report.Reasons | Group-Object Reason, { $_.Services -join ' ' })) {
        $first = $group.Group[0]
        $actions = $first.Actions
        if ($first.Services.Count) { $actions = $actions.Replace('Server', ($first.Services -join ' ')) }
        "[$actions] $($first.Reason) ($($group.Count))"
        foreach ($entry in ($group.Group | Select-Object -First 3)) {
            '  ' + ($entry.Path -replace '[^a-zA-Z0-9_./~ -]', '?')
        }
    }
}
