# Match shared libraries by their consumers before the host and module folders.
function Get-ServerTargets([string]$Path) {
    switch -CaseSensitive -Regex ($Path) {
        '^src/Server/SocialService/' { return 'SocialService' }
        '^src/Server/(DirectoryService|GameService\.Accounts)/' { return 'DirectoryService' }
        '^src/Server/GameService\.Accounts\.(Calls|Contracts)/' { return 'DirectoryService GameService' }
        '^src/Server/(SimulationWorker/|Common/Timing/)|^src/Shared/DotNet/GameSimulation/' {
            return 'SimulationWorker'
        }
        '^src/Server/Common/ChatText\.cs$' { return 'SocialService SimulationWorker' }
        '^src/Server/Common/SocialContracts\.cs$' { return 'DirectoryService SocialService' }
        '^src/Server/(GameService\.Platform/|GameService\.Module\.props$|Common/Networking/(Postgres|Redis)ConnectionString\.cs$)' {
            return 'DirectoryService GameService SocialService'
        }
        '^src/Server/(GameService(\.[^/]+)?/|Common/Progression/)' { return 'GameService' }
        '^src/Server/(Telemetry|Common/Contracts)/' { return 'DirectoryService GameService SimulationWorker' }
        '^src/Server/Common/((Abilities|Characters|Items|Quests|Worlds)/|Identity/ScopedGuid\.cs$)|^src/Shared/DotNet/GameProtocol/' {
            return 'GameService SimulationWorker'
        }
        '^src/Server/Common/|^src/Shared/DotNet/WorldData/|^deploy/Dockerfile$|^\.dockerignore$' {
            return 'DirectoryService GameService SocialService SimulationWorker'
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
            if ($Path -cmatch '^deploy/provision-(directory|social|group-2)\.sql$') {
                $owner = @{ 'directory' = 'DirectoryService'; 'social' = 'SocialService'; 'group-2' = 'GameService' }[$Matches[1]]
                return 'Server Database Review', "Check $($Matches[1]) database provisioning before deployment", $owner
            }
            if ($Path -cmatch '(Migration[^/]*\.cs|Schema\.cs|\.sql)$') {
                return 'Server Database', 'Check the migration plan and schema rollout', $targets
            }
            if (!$targets) { return 'Server Review', 'Identify affected services and infrastructure' }
            # What DirectoryService and GameService say to each other is a contract between two services.
            if ($Path -cmatch '(Contracts?|Endpoints?|Request|Response|JoinVersionCheck|ContentManifest|DirectoryGateway|SocialSocket)[^/]*\.cs$|^src/Server/GameService\.(Content|Accounts\.(Calls|Contracts))/') {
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
            return 'Server Client', 'Shared WorldData library', 'DirectoryService GameService SocialService SimulationWorker'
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
        '^(tools/|art/|observability/|docker-compose\..*yml$|Mmorpg\.slnx$|\.(editorconfig|gitattributes|gitignore|mcp\.json|env\.example)$)' {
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
    foreach ($component in 'Client', 'DirectoryService', 'GameService', 'SocialService', 'SimulationWorker', 'Assets', 'Database') {
        $state = if ($component -in $Report.Services -or $Report.$component) { 'REQUIRED' }
            elseif ($Report.Review) { 'REVIEW' } else { 'No change detected' }
        $label = if ($component -eq 'Database') { 'Migration check' } else { $component }
        '{0,-18} {1}' -f $label, $state
    }
    if ($Report.Decision -eq 'SERVER ONLY' -and $Report.Services.Count -eq 1 -and $Report.Services[0] -eq 'SocialService') {
        'With compatible contracts, leave the other services and the workers running.'
        'For local maintenance run ./tools/LocalStack.ps1 Stop Social then ./tools/LocalStack.ps1 Start Social'
    }
    $replaced = @($Report.Services | Where-Object { $_ -in 'DirectoryService', 'GameService' }) -join ' and '
    if ($replaced) {
        # Players notice nothing when the processes are replaced in turn, but only code that agrees
        # with the running workers can share the database with the version before it.
        if ($Report.Decision -eq 'SERVER ONLY' -and 'SimulationWorker' -notin $Report.Services) {
            "Replace the $replaced processes one at a time, so that players keep playing."
        }
        elseif ('SimulationWorker' -in $Report.Services) {
            "Stop the workers and every $replaced process, then migrate and start them again."
        }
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

# Compare each instance with its own baseline. Reuse a diff only for identical commits.
function Get-RunningReleaseImpact($Versions, [string]$Head, [string]$Stack, [string]$Environment, [switch]$Dirty) {
    $candidate = Invoke-Git rev-parse --verify --end-of-options "${Head}^{commit}"
    $reports = @{}
    $rows = @(foreach ($instance in $Versions) {
        $base = $instance.Version
        $component = $instance.Component
        $state = 'REVIEW'
        $changes = @()
        $revision = $base -creplace '^unverified-', ''
        if ($revision -cmatch '^[0-9a-f]{40}$' -and (Test-Git rev-parse --quiet --verify "${revision}^{commit}")) {
            if (!$reports.ContainsKey($revision)) { $reports[$revision] = Get-ReleaseImpact $revision $candidate }
            $changes = @($reports[$revision].Reasons | Where-Object {
                ($Stack -ne 'Local' -or $_.Path -cnotmatch '^(deploy/|\.dockerignore$)') -and
                ($component -in $_.Services -or ($component -eq 'Client' -and $_.Actions -match 'Client') -or
                    $_.Actions -match 'Review')
            })
            if (!$changes.Count -and $revision -ceq $base -and !$Dirty) { $state = 'No change detected' }
            elseif ($changes | Where-Object { $component -in $_.Services }) { $state = 'UPDATE' }
            elseif ($component -eq 'Client' -and $reports[$revision].Client) { $state = 'BUILD CLIENT' }
        }
        [pscustomobject]@{
            Name = $instance.Name
            Component = $component
            Version = $base
            Action = $state
            Review = ($Dirty -or $state -eq 'REVIEW' -or $revision -cne $base -or [bool]($changes | Where-Object { $_.Actions -match 'Review' }))
            Assets = [bool]($changes | Where-Object { $_.Actions -match 'Assets' -and $component -in $_.Services })
            Database = [bool]($changes | Where-Object { $_.Actions -match 'Database' -and $component -in $_.Services })
            Reasons = $changes
        }
    })
    [pscustomobject]@{
        Stack = $Stack
        Environment = $Environment
        Head = $candidate
        Dirty = [bool]$Dirty
        Review = [bool]($rows | Where-Object Review)
        Versions = $rows
    }
}

function Format-RunningReleaseImpact($Report) {
    "Running services ($($Report.Stack)) and published client ($($Report.Environment)) vs $($Report.Head)"
    foreach ($row in $Report.Versions) {
        $version = $row.Version -replace '([a-f0-9]{12})[a-f0-9]{28}$', '$1'
        $actions = @($row.Action)
        if ($row.Assets) { $actions += 'check assets' }
        if ($row.Database) { $actions += 'check migrations' }
        if ($row.Review -and $row.Action -ne 'REVIEW') { $actions += 'REVIEW' }
        '{0,-18} {1,-25} {2}' -f $row.Name, $version, ($actions -join ', ')
    }
    if ($Report.Dirty) { 'Uncommitted changes are excluded. Compare again from a clean checkout.' }
    if ($Report.Review) { 'Resolve unknown versions and review items before release. See -Json for details.' }
    if ($Report.Versions.Version -match '^unverified-') { 'Unverified source versions do not establish a clean build.' }
    if ('unpublished' -in $Report.Versions.Version) { 'No published client. Local builds do not count as releases.' }
    'Only committed changes are compared. Check asset publication and compatibility separately.'
}
