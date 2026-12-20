# First match wins. Keep generated data ahead of shared code and player scripts
# ahead of downloadable assets. Review means a path cannot settle compatibility.
function Get-ReleaseRule([string]$Path) {
    switch -CaseSensitive -Regex ($Path) {
        '^(docs/|tests/|\.github/|[^/]+\.md$|content/.+\.md$|src/Client/Assets/Tests(/|\.meta$))' {
            return 'None', 'Documentation, tests or CI'
        }
        '^src/Server/.*(Migration[^/]*\.cs|Schema\.cs|\.sql)$|^deploy/.*\.sql$' {
            return 'Server Database', 'Check the migration plan and schema rollout'
        }
        '^src/Server/.*(Contracts?|Endpoints?|Request|Response|JoinVersionCheck|ContentManifest)[^/]*\.cs$|^src/Server/GameService\.Content/' {
            return 'Server Review', 'Check API and join behavior with the installed client'
        }
        '^src/Server/|^src/Shared/DotNet/|^deploy/|^\.dockerignore$' {
            return 'Server', 'Server code, build or deployment'
        }
        '^content/worlds/[^/]+/(collision\.json|rooms/)|^src/Shared/WorldData/Generated/WorldCollision[/.]' {
            return 'Server Assets', 'Ship the World and matching worker collision together'
        }
        '^content/worlds/[^/]+/world\.json$' {
            return 'Server Review', 'Check scene references, World bounds and collision'
        }
        '^content/(text|progression)/|^src/Shared/WorldData/Generated/Text[/.]' {
            return 'Server', 'Update GameService with compatible text or progression data'
        }
        '^content/(items|quests|abilities)/|^src/Shared/WorldData/Generated/(Items|Quests|Abilities)[/.]' {
            return 'Server', 'Update GameService and workers with matching catalogs'
        }
        '^content/(actors|characters|combat|development)/|^content/worlds/[^/]+/actor-spawns\.json$|^src/Shared/WorldData/Generated/(Actors|Worlds)[/.]' {
            return 'Server', 'Update services that read the gameplay data'
        }
        '^src/Shared/WorldData/Client/|^src/Client/Assets/Content/Config/' {
            return 'Client', 'Client library or local configuration'
        }
        '^src/Shared/WorldData/Editor/|^src/Client/Assets/Editor/|^tools/(Build-Client\.ps1|ProtocolGenerator/|ContentPipeline/|[^/]+Compiler/)' {
            return 'Review', 'Check effects on built or generated output'
        }
        '^src/Shared/(GameProtocol|GameSimulation|WorldData/Runtime)/' {
            return 'Server Client', 'Shared code or protocol. Check old client support before rollout'
        }
        '^src/Client/.*\.(cs|asmdef|asmref|dll|shader|shadergraph|hlsl|compute)(\.meta)?$' {
            return 'Client', 'Player code or shader'
        }
        '^src/Client/Assets/(Content/(Audio|Items|Worlds|WorldActors|Bodies|Player)/|Prefabs/(Player|WorldActors|UndergroundRooms)/|Scenes/DevelopmentWorld[0-9]+\.unity(\.meta)?$)' {
            return 'Server Assets', 'Publish compatible assets and pin the release on GameService'
        }
        '^src/Client/Assets/(Art|AddressableAssetsData)/' {
            return 'Server Assets Review', 'Check asset dependencies, local references and shader support'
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
        $actions, $reason = Get-ReleaseRule $path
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
        [pscustomobject]@{ Actions = $actions; Reason = $reason; Path = $path }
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
        Client = 'Client' -in $required
        Assets = 'Assets' -in $required
        Database = 'Database' -in $required
        Review = 'Review' -in $required
        Reasons = $reasons
    }
}

function Format-ReleaseImpact($Report) {
    "Release impact - $($Report.Decision)"
    "$($Report.Base) -> $($Report.Head) ($($Report.Reasons.Count) files)"
    foreach ($component in 'Client', 'Server', 'Assets', 'Database') {
        $state = if ($Report.$component) { 'REQUIRED' } elseif ($Report.Review) { 'REVIEW' } else { 'No change detected' }
        $label = if ($component -eq 'Database') { 'Migration check' } else { $component }
        '{0,-18} {1}' -f $label, $state
    }
    if ($Report.Review) { 'Resolve all Review items before deciding what to publish.' }
    'Assumes compatible data and API behavior. Verify older clients before rollout.'
    foreach ($group in ($Report.Reasons | Group-Object Reason)) {
        $first = $group.Group[0]
        "[$($first.Actions)] $($group.Name) ($($group.Count))"
        foreach ($entry in ($group.Group | Select-Object -First 3)) {
            '  ' + ($entry.Path -replace '[^a-zA-Z0-9_./~ -]', '?')
        }
    }
}
