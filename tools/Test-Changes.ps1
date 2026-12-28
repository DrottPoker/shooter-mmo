# Runs the checks that the changes of this branch can affect. Before a push it takes the place of
# the full quality gate in docs/LOCAL_DEVELOPMENT.md, which CI runs for every pull request, so a
# task waits seconds or a few minutes instead of the whole gate. It speeds up the loop and never
# replaces CI.
#
# The changes are every file that differs from the merge base with -Base, committed or not, and
# every untracked file. The first rule in $rules that matches a file names the checks the file can
# affect. A .NET file selects the projects that contain it, through the project folder or an item
# that a project file links, and every project that references those projects, and their test
# projects run. A file that no rule matches runs the full gate; the check of the rules, which
# every run starts with and CI runs alone with -VerifyRules, fails on such a file so that every
# new kind of file gets its rule.
#
# Exit codes: 0 every selected check passed, 1 a check failed, 2 the checks could not start.
param(
    [string]$Base = "origin/development",
    # Repository paths to check instead of the changes of the branch. With -Plan it shows what a
    # change to them would run.
    [string[]]$Path = @(),
    # Runs the full quality gate whatever changed.
    [switch]$All,
    # Prints the changed files and the checks they select, and runs nothing.
    [switch]$Plan,
    # Keep successful command output in TestResults/checks.log.
    [switch]$Compact,
    # Run Unity after .NET on machines with limited resources.
    [switch]$Sequential,
    # Runs no test of Category=Integration, so PostgreSQL and Redis are not needed.
    [switch]$SkipIntegration,
    # Leaves the Unity suites to CI.
    [switch]$SkipUnity,
    # Fails when a tracked file matches no rule or a rule names an unknown project, and runs
    # nothing else.
    [switch]$VerifyRules,
    # For .github/workflows/ci.yml: answers whether CI must run its jobs for the changes from
    # -Base to HEAD. Writes "skip" when every changed file is one that no CI job reads, and "run"
    # otherwise, also when nothing changed or the changes cannot be read. Runs nothing else.
    [switch]$CiGate
)

$ErrorActionPreference = "Stop"
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path

# Stream into a log without changing the checks or their exit codes. A second script
# scope keeps the output policy separate from the selection and execution logic.
if ($Compact -and -not ($VerifyRules -or $CiGate)) {
    $null = $PSBoundParameters.Remove("Compact")
    $directory = [IO.Directory]::CreateDirectory((Join-Path $repositoryRoot "TestResults"))
    $log = Join-Path $directory.FullName "checks.log"
    $writer = [IO.StreamWriter]::new($log, $false)
    $writer.AutoFlush = $true
    $observation = @{ checks = @() }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $summary = $false
    $inPlan = $false
    $failures = [Collections.Generic.List[string]]::new()
    try {
        & $PSCommandPath @PSBoundParameters *>&1 | ForEach-Object {
            $line = "$_"
            $writer.WriteLine($line)
            if ($line -eq "Summary:") { $summary = $true }
            if ($summary -or $line -match '^Result:|^Warnings?\b|\bwarning [A-Z]+\d+:|^OK \(skipped=|^All \d+ tests|^Unity \w+ tests passed:|^  \d+/\d+ passed') {
                Write-Host $line
                if ($line -match '^  FAILED\s+(.+?)\s+\d+ s$') { $failures.Add($Matches[1]) }
            }
            elseif ($Plan -and $line -match '^  [^ ]' -and $inPlan) {
                Write-Host ($line -replace ': .*$', '' -replace ' of projects$', '' -replace 'integration tests in .+? \(', 'integration tests (')
            }
            if ($line -eq "Selected checks:") { $inPlan = $true }
        }
        $code = $LASTEXITCODE
        if ($null -eq $code) { throw "The checks did not return an exit code." }
    }
    finally {
        $writer.Dispose()
    }
    if (-not $Plan) {
        try {
            . "$PSScriptRoot/ci/Delivery.ps1"
            $observation.seconds = [Math]::Round($watch.Elapsed.TotalSeconds, 3)
            $observation.logBytes = (Get-Item -LiteralPath $log).Length
            $observation.exitCode = $code
            $observation.sequential = [bool]$Sequential
            $observation.failures = @(Get-CheckFailures $log)
            Write-DeliveryEvent checks $observation
        }
        catch { Write-Warning 'Could not save local check metrics.' }
    }
    if ($code -ne 0) {
        if ($failures.Count -eq 0) { Get-Content -LiteralPath $log -Tail 30 }
        else {
            $show = $false
            foreach ($line in [IO.File]::ReadLines($log)) {
                if ($line.StartsWith("== ")) { $show = $failures.Contains($line.Substring(3)) }
                if ($line -eq "Summary:") { break }
                if ($show) { Write-Host $line }
            }
        }
    }
    Write-Host "Log: $log"
    exit $code
}

# The checks a rule can name:
#   full             the full quality gate
#   none             nothing to check
#   owner            the .NET projects that contain the file, if any, and every project that
#                    references them; a non-code file of a production or tool project also runs
#                    every .NET test, because tests read the configuration of other projects
#   owner!           the same, and the full gate when no project contains the file
#   all-tests        every .NET test project
#   test:<project>   one .NET test project
#   unity            the Unity EditMode and PlayMode suites
#   art              tools/art/Verify-ArtAssets.ps1
#   blender-python   the art pipeline's Python tests in tools/art/blender/tests, without Blender
#   deps             tools/Verify-DependencyPolicy.ps1
#   gate-helpers     local result validation, Unity worker and CI reuse tests
#   unity-restore    tools/ci/Test-UnityCommon.ps1
#   crowd            tools/ci/Test-ClientCrowdCommon.ps1
#   load-lifecycle   tools/ci/Test-LoadLifecycle.ps1
#   local-database   tools/ci/Test-LocalDatabase.ps1
#   art-views        tools/ci/Test-ArtViews.ps1
#   ci-images        the integration and BuildKit manifests in the CI workflow
#   observability    tools/Verify-Observability.ps1
#   deploy           tools/Verify-Deployment.ps1
#   verify-content   the item catalog, world collision, world actor, quest catalog, ability catalog, and
#                    text table verifiers
#   verify-protocol  the realtime protocol verifier
# A content compiler's verifier also runs whenever its tool project is selected, and every
# changed PowerShell script gets a syntax check.
#
# SkipsCi marks a rule whose files no CI job reads either. CI skips its jobs for a change that
# touches only such files, so mark a rule only when that holds for every file it matches.
$rules = @(
    @{ Pattern = '^(Directory\.Build\.(props|targets)|global\.json|Mmorpg\.slnx|\.editorconfig|\.gitattributes|tests/Directory\.Build\.props|tests/TestOutput/.+|tools/Test-Changes\.ps1)$'
        Checks = @("full"); Reason = "shared build, format, or test settings" },
    @{ Pattern = '^tools/(Verify-TestResults|Start-Task|Review-Changes|Show-Delivery|Show-ReleaseImpact|Wait-PullRequest|Complete-PullRequest|ci/(CheckWorkers|Delivery|ReleaseImpact|ReleaseVersions|Test-ReleaseImpact|VerifiedMerge|Test-QualityGate|UnityCheck))\.ps1$'
        Checks = @("gate-helpers"); Reason = "CI evidence and test output validation" },
    @{ Pattern = '^docs/MONITORING\.md$'
        Checks = @("test:Mmorpg.SimulationWorker.Tests"); Reason = "a realtime metric test reads it" },
    @{ Pattern = '^docs/GAME_SERVICE_MODULES\.md$'
        Checks = @("test:Mmorpg.GameService.Tests", "local-database"); Reason = "the migration history test reads its migration table, and the local stack names its section about the import" },
    @{ Pattern = '^content/worlds/[^/]+/rooms/room-list\.md$'
        Checks = @("unity"); Reason = "the generated list of a World's rooms, which a Unity test compares with the room maps" },
    @{ Pattern = '\.md$'
        Checks = @("none"); Reason = "documentation"; SkipsCi = $true },
    @{ Pattern = '^deploy/(Caddyfile|docker-compose\.production-like\.yml)$'
        Checks = @("deploy", "test:Mmorpg.DirectoryService.Tests"); Reason = "the proxy, which the load measurements start as it is deployed" },
    @{ Pattern = '^(deploy/.+|\.dockerignore|\.gitignore|\.github/workflows/deploy-smoke\.yml|tools/(New-DeploySecrets|Start-DeployStack|Stop-DeployStack|Test-DeployStack|Verify-Deployment)\.ps1)$'
        Checks = @("deploy"); Reason = "the production-like stack: its Compose file, Dockerfile, build context, and secrets are checked without starting it; the weekly workflow starts it" },
    @{ Pattern = '^\.github/workflows/ci\.yml$'
        Checks = @("ci-images", "all-tests", "observability", "deploy"); Reason = "CI container images, integration tests and deployment checks" },
    @{ Pattern = '^(\.github/.+|\.mcp\.json|\.env\.example|docker-compose\.yml|docker-compose\.stack-stress(-group-2)?\.yml)$'
        Checks = @("none"); Reason = "read by no local check; CI runs its own workflow" },
    @{ Pattern = '^docker-compose\.test\.yml$'
        Checks = @("all-tests"); Reason = "the test containers" },
    @{ Pattern = '^(observability/.+|docker-compose\.observability\.yml|tools/Verify-Observability\.ps1)$'
        Checks = @("observability", "all-tests"); Reason = "monitoring configuration, whose metric names tests compare" },
    @{ Pattern = '^(content|tests/Fixtures|src/Shared/WorldData/Generated)/'
        Checks = @("owner", "all-tests", "unity", "verify-content"); Reason = "content or generated data that tests and the Unity Editor read" },
    @{ Pattern = '^src/Shared/GameProtocol/Schema~/'
        Checks = @("verify-protocol", "test:Mmorpg.Tools.Tests", "unity"); Reason = "the realtime protocol schema" },
    @{ Pattern = '^src/Shared/'
        Checks = @("owner", "unity"); Reason = "a shared Unity package, partly linked into .NET projects" },
    @{ Pattern = '^src/Client/Packages/'
        Checks = @("unity", "deps"); Reason = "the Unity packages" },
    @{ Pattern = '^src/Client/Assets/Art/'
        Checks = @("unity", "art"); Reason = "exported art" },
    @{ Pattern = '^src/Client/Assets/Scripts/.*\.cs$'
        Checks = @("owner", "unity", "test:Mmorpg.Shared.Tests"); Reason = "UiTextTests compares all client script keys with the UI text table" },
    @{ Pattern = '^src/Client/'
        Checks = @("owner", "unity"); Reason = "the Unity client" },
    # Only the Python run reads the test files themselves; Unity writes and reads the fixtures
    # below them, which the next rule covers.
    @{ Pattern = '^tools/art/blender/tests/[^/]+\.(py|txt)$'
        Checks = @("blender-python"); Reason = "the art pipeline's Python tests" },
    # The baseline of the game views and their standard set, which the art check and the Python tests
    # read and Unity does not.
    @{ Pattern = '^art/Views/[^/]+\.json$'
        Checks = @("art", "blender-python"); Reason = "the baseline of the game views, which the art check and the Python tests read" },
    @{ Pattern = '^tools/art/views/[^/]+\.json$'
        Checks = @("art", "blender-python"); Reason = "the standard set of the game views, which the art check and the Python tests read" },
    # The Unity Editor reads the art manifests and skeletons, and a Unity test the clip speeds in
    # the Blender animation script.
    @{ Pattern = '^(art|tools/art/blender)/'
        Checks = @("art", "blender-python", "unity"); Reason = "art sources, approvals, and Blender scripts that Unity reads" },
    # The helpers of the game views, the shared helpers they stand on, and the build's review page, which
    # their own check runs without Blender.
    @{ Pattern = '^tools/(art/(ArtViews|ArtPipelineCommon|ArtReviewPage|WorldProfile|Capture-GameViews)|ci/Test-ArtViews)\.ps1$'
        Checks = @("art", "blender-python", "art-views"); Reason = "the helpers of the game views, the shared art helpers, the review page, and their check" },
    # The Python tests compare the tables and the content version that the shared helpers keep, and
    # read every script for how it calls Blender and what it records.
    @{ Pattern = '^tools/art/[^/]+\.ps1$'
        Checks = @("art", "blender-python"); Reason = "the art pipeline scripts, whose tables, Blender calls, and records the Python tests compare" },
    @{ Pattern = '^tools/art/retarget/[^/]+\.json$'
        Checks = @("blender-python"); Reason = "a retarget map, which the art pipeline's Python tests read" },
    @{ Pattern = '^tools/Verify-DependencyPolicy\.ps1$'
        Checks = @("deps", "gate-helpers"); Reason = "the dependency policy and its fixtures" },
    @{ Pattern = '^tools/load/client-[^/]+\.json$'
        Checks = @("crowd", "test:Mmorpg.Tools.Tests"); Reason = "the scenarios of the client crowd measurement and the client benchmark, which a tools test loads" },
    @{ Pattern = '^tools/DeployStackCommon\.ps1$'
        Checks = @("deploy", "local-database"); Reason = "the helpers of the production-like stack, which the local stack uses too" },
    @{ Pattern = '^tools/(LocalStack|LocalStackCommon|LocalDatabase|Initialize-ServiceDatabases|ci/Test-LocalDatabase)\.ps1$'
        Checks = @("local-database"); Reason = "the local stack, and what it does to .env and to the local databases" },
    @{ Pattern = '^tools/(LoadLifecycle|ci/Test-LoadLifecycle)\.ps1$'
        Checks = @("load-lifecycle"); Reason = "the rules that stop and clean up a load run, and their check" },
    @{ Pattern = '^tools/(benchmarks/|capacity/|(Benchmark|ControlPanel|Get-Capacity|Measure-Capacity|ProcessorSets|IntegratedStack|LoadStack|Test-ClientLoad|Test-Load|Wait-QuietHost)\.ps1$)'
        Checks = @("test:Mmorpg.Tools.Tests"); Reason = "benchmark definitions, saved capacity measurements and load entry points" },
    @{ Pattern = '^tools/load/'
        Checks = @("test:Mmorpg.Tools.Tests"); Reason = "load scenarios, the quality boundary, and baselines, which a tools test loads" },
    @{ Pattern = '^tools/(UnityCommon|ci/Test-UnityCommon)\.ps1$'
        Checks = @("unity", "unity-restore"); Reason = "the helpers that put the working tree back after a Unity run, and their check" },
    @{ Pattern = '^tools/(Measure-ClientCrowd|ClientCrowdCommon|LoadMonitor|ci/Test-ClientCrowdCommon)\.ps1$'
        Checks = @("crowd"); Reason = "the client crowd measurement, its helpers, and their check" },
    @{ Pattern = '^tools/Run-Unity(Editor)?Tests\.ps1$'
        Checks = @("unity"); Reason = "a Unity test runner" },
    @{ Pattern = '^tools/[^/]+\.ps1$'
        Checks = @("none"); Reason = "a tool script" },
    @{ Pattern = '^tools/ci/[^/]+\.ps1$'
        Checks = @("none"); Reason = "a setup script of the self-hosted runner" },
    @{ Pattern = '^tools/(ContentPipeline|ItemCatalogCompiler|WorldActorCompiler|WorldCollisionCompiler|QuestCatalogCompiler)/'
        Checks = @("owner!", "unity"); Reason = "a content compiler that the Unity Editor runs" },
    @{ Pattern = '^src/Server/DirectoryService/Database/GameDatabaseImport\.cs$'
        Checks = @("owner!", "local-database"); Reason = "the import, whose oldest game the local stack names" },
    @{ Pattern = '^(src/Server|tools|tests)/'
        Checks = @("owner!"); Reason = "a .NET project" }
)

$verifiers = @(
    @{ Name = "item catalog"; Tool = "Mmorpg.Tools.ItemCatalogCompiler"; Token = "verify-content" },
    @{ Name = "world actors"; Tool = "Mmorpg.Tools.WorldActorCompiler"; Token = "verify-content" },
    @{ Name = "world collision"; Tool = "Mmorpg.Tools.WorldCollisionCompiler"; Token = "verify-content" },
    @{ Name = "quest catalog"; Tool = "Mmorpg.Tools.QuestCatalogCompiler"; Token = "verify-content" },
    @{ Name = "ability catalog"; Tool = "Mmorpg.Tools.AbilityCatalogCompiler"; Token = "verify-content" },
    @{ Name = "text tables"; Tool = "Mmorpg.Tools.TextTableCompiler"; Token = "verify-content" },
    @{ Name = "realtime protocol"; Tool = "Mmorpg.Tools.ProtocolGenerator"; Token = "verify-protocol" }
)

# Windows PowerShell 5.1 turns native stderr into errors under "Stop" once it is redirected, so
# native commands run with errors suspended and their exit code decides. Output streams to the
# console.
function Invoke-Native([string]$FilePath, [string[]]$ArgumentList) {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & $FilePath @ArgumentList 2>&1 | ForEach-Object { Write-Host "$_" }
        $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
}

# Returns the stdout lines of a native command and its exit code; stderr reaches the console.
function Get-NativeLines([string]$FilePath, [string[]]$ArgumentList) {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $lines = @(& $FilePath @ArgumentList)
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
    [pscustomobject]@{ ExitCode = $exitCode; Lines = @($lines | Where-Object { $_ } | ForEach-Object { "$_" }) }
}

function Get-GitLines([string[]]$ArgumentList) {
    $result = Get-NativeLines "git" (@("-c", "core.quotepath=off") + $ArgumentList)
    if ($result.ExitCode -ne 0) {
        throw "git $($ArgumentList -join ' ') failed with exit code $($result.ExitCode)."
    }
    $result.Lines
}

function Resolve-RepositoryPath([string]$Directory, [string]$RelativePath) {
    $parts = New-Object System.Collections.Generic.List[string]
    foreach ($part in (("$Directory/" + $RelativePath.Replace('\', '/')) -split '/')) {
        if ($part -eq "" -or $part -eq ".") { continue }
        if ($part -eq "..") {
            if ($parts.Count -gt 0) { $parts.RemoveAt($parts.Count - 1) }
            continue
        }
        $parts.Add($part)
    }
    $parts -join '/'
}

# A linked item with a wildcard covers the folder before its first wildcard segment.
function Get-LinkScope([string]$Path) {
    $fixed = New-Object System.Collections.Generic.List[string]
    foreach ($segment in ($Path -split '/')) {
        if ($segment -match '[*?]') {
            return (($fixed -join '/') + '/')
        }
        $fixed.Add($segment)
    }
    $Path
}

function Get-Projects {
    $projects = @{}
    foreach ($path in (Get-GitLines @("ls-files", "*.csproj"))) {
        $name = [IO.Path]::GetFileNameWithoutExtension($path)
        $directory = $path.Substring(0, $path.LastIndexOf('/'))
        [xml]$xml = Get-Content -Raw -LiteralPath (Join-Path $repositoryRoot $path)
        $references = @($xml.SelectNodes("//ProjectReference") |
            ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_.Include.Replace('\', '/')) })
        # Imported MSBuild files shape the build like the project file itself; imports through
        # MSBuild properties are the shared props that the full gate covers.
        $codeLinks = @(@($xml.SelectNodes("//Compile[@Include]") |
                ForEach-Object { Get-LinkScope (Resolve-RepositoryPath $directory $_.Include) }) +
            @($xml.SelectNodes("//Import[@Project]") | Where-Object { $_.Project -notmatch '\$\(' } |
                ForEach-Object { Resolve-RepositoryPath $directory $_.Project }))
        $dataLinks = @($xml.SelectNodes("//Content[@Include] | //None[@Include] | //EmbeddedResource[@Include]") |
            ForEach-Object { Get-LinkScope (Resolve-RepositoryPath $directory $_.Include) })
        $projects[$name] = [pscustomobject]@{
            Name = $name
            Path = $path
            Directory = "$directory/"
            References = $references
            CodeLinks = $codeLinks
            DataLinks = $dataLinks
            IsTest = $name.EndsWith(".Tests")
        }
    }
    $projects
}

function Test-InScope([string]$Path, [string]$Scope) {
    if ($Scope.EndsWith('/')) { return $Path.StartsWith($Scope, [StringComparison]::Ordinal) }
    [string]::Equals($Path, $Scope, [StringComparison]::Ordinal)
}

# The projects that contain a file: Code when they compile it, Data when they only copy it.
function Get-Owners($Projects, [string]$Path) {
    $code = New-Object System.Collections.Generic.List[string]
    $data = New-Object System.Collections.Generic.List[string]
    foreach ($project in $Projects.Values) {
        if ($Path.StartsWith($project.Directory, [StringComparison]::Ordinal) -or
            @($project.CodeLinks | Where-Object { Test-InScope $Path $_ }).Count -gt 0) {
            $code.Add($project.Name)
        }
        elseif (@($project.DataLinks | Where-Object { Test-InScope $Path $_ }).Count -gt 0) {
            $data.Add($project.Name)
        }
    }
    [pscustomobject]@{ Code = @($code); Data = @($data) }
}

function Find-Rule([string]$Path) {
    foreach ($rule in $rules) {
        if ($Path -match $rule.Pattern) {
            return $rule
        }
    }
    $null
}

# Every project that references one of the given projects, directly or through others.
function Get-Dependents($Projects, [string[]]$Names) {
    $selected = New-Object 'System.Collections.Generic.HashSet[string]'
    $queue = New-Object System.Collections.Generic.Queue[string]
    foreach ($name in $Names) {
        if ($selected.Add($name)) { $queue.Enqueue($name) }
    }
    while ($queue.Count -gt 0) {
        $current = $queue.Dequeue()
        foreach ($project in $Projects.Values) {
            if ($project.References -contains $current -and $selected.Add($project.Name)) {
                $queue.Enqueue($project.Name)
            }
        }
    }
    @($selected)
}

function Get-Selection($Projects, [string[]]$Files) {
    $selection = [pscustomobject]@{
        Full = [bool]$All
        Lines = New-Object System.Collections.Generic.List[string]
        Tokens = New-Object 'System.Collections.Generic.HashSet[string]'
        Owners = New-Object 'System.Collections.Generic.HashSet[string]'
        FormatFiles = New-Object System.Collections.Generic.List[string]
        Scripts = New-Object System.Collections.Generic.List[string]
    }
    foreach ($file in $Files) {
        if ($file.EndsWith(".ps1") -and (Test-Path -LiteralPath (Join-Path $repositoryRoot $file))) {
            $selection.Scripts.Add($file)
        }
        $rule = Find-Rule $file
        if (-not $rule) {
            $selection.Full = $true
            $selection.Lines.Add("  $file -> full gate (no rule matches this file)")
            continue
        }
        $checks = New-Object System.Collections.Generic.List[string]
        foreach ($token in $rule.Checks) {
            if ($token -eq "full") {
                $selection.Full = $true
            }
            if ($token -notlike "owner*") {
                $null = $selection.Tokens.Add($token)
                $checks.Add($token)
                continue
            }
            $owners = Get-Owners $Projects $file
            $names = @($owners.Code) + @($owners.Data)
            if ($names.Count -eq 0) {
                if ($token -eq "owner!") {
                    $selection.Full = $true
                    $checks.Add("full (no project contains it)")
                }
                continue
            }
            foreach ($name in $names) { $null = $selection.Owners.Add($name) }
            $checks.Add("projects " + ($names -join ", "))
            $extension = [IO.Path]::GetExtension($file).ToLowerInvariant()
            if ($extension -eq ".cs" -and @($owners.Code).Count -gt 0) {
                if (Test-Path -LiteralPath (Join-Path $repositoryRoot $file)) { $selection.FormatFiles.Add($file) }
            }
            elseif ($extension -in @(".csproj", ".props", ".targets") -or $file.EndsWith("packages.lock.json")) {
                $null = $selection.Tokens.Add("deps")
                $checks.Add("deps")
            }
            elseif (@($owners.Code | Where-Object { -not $Projects[$_].IsTest -and $file.StartsWith($Projects[$_].Directory, [StringComparison]::Ordinal) }).Count -gt 0) {
                # Tests read the configuration files of other projects, such as appsettings.json.
                $null = $selection.Tokens.Add("all-tests")
                $checks.Add("all-tests")
            }
        }
        if ($checks.Count -eq 0) { $checks.Add("nothing") }
        $selection.Lines.Add("  $file -> $($checks -join '; ') ($($rule.Reason))")
    }
    $selection
}

# Whether CI must run its jobs for a change to these files: "skip" only when every file matches a
# rule that SkipsCi marks. No file at all is "run", because it means the change could not be seen.
function Get-CiGate([string[]]$Files) {
    if ($Files.Count -eq 0) { return "run" }
    foreach ($file in $Files) {
        $rule = Find-Rule $file
        if (-not $rule -or -not $rule.SkipsCi) { return "run" }
    }
    "skip"
}

# The Markdown file names that code holds as a string, such as "MONITORING.md" in a test that
# reads the document. A name in a string means that something may read the file, so CI must not
# skip for it. This script is left out, because its examples name documents that nothing reads.
function Get-MarkdownReferences {
    # Untracked files count too, so a new file is checked before its first commit.
    $found = Get-NativeLines "git" @("grep", "--untracked", "-l", "-I", "-F", ".md", "--", "*.cs", "*.py", "*.ps1")
    if ($found.ExitCode -gt 1) { throw "git grep for Markdown file names failed with exit code $($found.ExitCode)." }
    foreach ($source in ($found.Lines | Where-Object { $_ -ne "tools/Test-Changes.ps1" })) {
        $text = Get-Content -Raw -LiteralPath (Join-Path $repositoryRoot $source)
        foreach ($match in [regex]::Matches("$text", '[''"]([^''"\s]*\.md)[''"]')) {
            [pscustomobject]@{ Source = $source; Name = $match.Groups[1].Value.Replace('\', '/') }
        }
    }
}

# Every tracked file must match a rule, a rule that needs a containing project must find one,
# every project a rule or verifier names must exist, and the CI gate must answer as pinned.
function Test-Rules($Projects) {
    $problems = New-Object System.Collections.Generic.List[string]
    # A wrong answer here would let a change past CI unchecked, so the answers are pinned.
    $gateCases = @(
        @{ Files = @("docs/GAME_DESIGN.md"); Expected = "skip" },
        @{ Files = @("README.md", "content/items/README.md"); Expected = "skip" },
        @{ Files = @(); Expected = "run" },
        @{ Files = @("docs/MONITORING.md"); Expected = "run" },
        @{ Files = @("docs/GAME_SERVICE_MODULES.md"); Expected = "run" },
        @{ Files = @("docs/GAME_DESIGN.md", "src/Server/GameService/Program.cs"); Expected = "run" },
        @{ Files = @(".github/workflows/ci.yml"); Expected = "run" },
        @{ Files = @("tools/Test-Changes.ps1"); Expected = "run" },
        @{ Files = @("tools/Wait-PullRequest.ps1"); Expected = "run" },
        @{ Files = @("content/items/definitions/weapon.iron_sword.json"); Expected = "run" },
        @{ Files = @("src/Client/Assets/Notes.md.meta"); Expected = "run" },
        @{ Files = @("a-file-that-no-rule-matches"); Expected = "run" }
    )
    foreach ($case in $gateCases) {
        $actual = Get-CiGate $case.Files
        if ($actual -ne $case.Expected) {
            $problems.Add("the CI gate answers $actual for [$($case.Files -join ', ')] and must answer $($case.Expected)")
        }
    }
    $tracked = @(Get-GitLines @("ls-files", "--cached", "--others", "--exclude-standard") | Sort-Object -Unique)
    $trackedMarkdown = @($tracked | Where-Object { $_.EndsWith(".md", [StringComparison]::Ordinal) })
    foreach ($reference in (Get-MarkdownReferences)) {
        if ($reference.Name.Contains('*')) {
            $problems.Add("$($reference.Source) reads Markdown files by the pattern $($reference.Name), so CI cannot skip for documentation; name the files it reads")
            continue
        }
        # The name may be a whole path or only the file's own name, as in Path.Combine.
        $ownName = $reference.Name.Substring($reference.Name.LastIndexOf('/') + 1)
        foreach ($file in @($trackedMarkdown | Where-Object { $_ -ceq $ownName -or $_.EndsWith("/$ownName", [StringComparison]::Ordinal) })) {
            $rule = Find-Rule $file
            if ($rule -and $rule.SkipsCi) {
                $problems.Add("$($reference.Source) names $($reference.Name), so a test or a check may read $file, and CI would skip for a change to it; give $file a rule of its own above the rule it matches now")
            }
        }
    }
    foreach ($file in $tracked) {
        $rule = Find-Rule $file
        if (-not $rule) {
            $problems.Add("no rule matches $file")
        }
        elseif ($rule.Checks -contains "owner!") {
            $owners = Get-Owners $Projects $file
            if (@($owners.Code).Count + @($owners.Data).Count -eq 0) {
                $problems.Add("no .NET project contains $file, so a change to it would run the full gate; give it a rule")
            }
        }
    }
    foreach ($rule in $rules) {
        foreach ($token in @($rule.Checks | Where-Object { $_ -like "test:*" })) {
            if (-not $Projects.ContainsKey($token.Substring(5))) { $problems.Add("rule $($rule.Pattern) names unknown project $($token.Substring(5))") }
        }
    }
    foreach ($verifier in $verifiers) {
        if (-not $Projects.ContainsKey($verifier.Tool)) { $problems.Add("verifier $($verifier.Name) names unknown project $($verifier.Tool)") }
    }
    if ($problems.Count -gt 0) {
        $problems | ForEach-Object { Write-Host "  $_" }
        Write-Host "  $($problems.Count) problems in the test selection rules of tools/Test-Changes.ps1"
        return $false
    }
    Write-Host "  Every one of $($tracked.Count) tracked files matches a test selection rule."
    $true
}

function New-SolutionFilter($Projects, [string[]]$Names, [string]$Label) {
    $path = Join-Path ([IO.Path]::GetTempPath()) "mmorpg-test-changes-$PID-$Label.slnf"
    $content = [ordered]@{
        solution = [ordered]@{
            path = (Join-Path $repositoryRoot "Mmorpg.slnx")
            projects = @($Names | Sort-Object | ForEach-Object { $Projects[$_].Path.Replace('/', '\') })
        }
    }
    [IO.File]::WriteAllText($path, ($content | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding $false))
    $path
}

function Find-EnvFile {
    $local = Join-Path $repositoryRoot ".env"
    if (Test-Path -LiteralPath $local) { return $local }
    # A worktree has no .env of its own; the main checkout holds it.
    $commonDirectory = @(Get-GitLines @("rev-parse", "--path-format=absolute", "--git-common-dir"))[0]
    $main = Join-Path (Split-Path -Parent $commonDirectory) ".env"
    if (Test-Path -LiteralPath $main) { return $main }
    $null
}

function Read-EnvValue([string]$EnvFile, [string]$Name) {
    foreach ($line in (Get-Content -LiteralPath $EnvFile)) {
        if ($line -match "^\s*$Name\s*=(.*)$") { return $Matches[1].Trim() }
    }
    $null
}

# Points the tests at PostgreSQL and Redis. Values that are already set are used as they are;
# otherwise they come from .env, and the test containers start unless they run already. Returns
# what Restore-TestServices needs to undo.
function Initialize-TestServices {
    $state = [pscustomobject]@{ Variables = @{}; EnvFile = $null; Started = $false }
    $names = @("MMORPG_TEST_POSTGRES", "MMORPG_TEST_REDIS")
    $missing = @($names | Where-Object { [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($_)) })
    if ($missing.Count -eq 0) { return $state }

    $envFile = Find-EnvFile
    if (-not $envFile) {
        throw "$($missing -join ' and ') are not set and no .env file was found. Set them as tests/README.md shows, or pass -SkipIntegration."
    }
    foreach ($name in $missing) {
        $value = Read-EnvValue $envFile $name
        if ([string]::IsNullOrWhiteSpace($value)) {
            throw "$name is neither set nor in $envFile. Add it as .env.example shows, or pass -SkipIntegration."
        }
        $state.Variables[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $value)
    }
    if ("$env:MMORPG_TEST_POSTGRES" -match '(?i)Host\s*=\s*localhost') {
        Write-Host "Warning: MMORPG_TEST_POSTGRES uses Host=localhost; with Host=127.0.0.1 every new connection is about two seconds faster."
    }

    $state.EnvFile = $envFile
    $compose = @("compose", "--env-file", $envFile, "-f", (Join-Path $repositoryRoot "docker-compose.test.yml"))
    $running = Get-NativeLines "docker" ($compose + @("ps", "--status", "running", "--services"))
    if ($running.ExitCode -ne 0) {
        throw "Docker is not available for the test containers. Start Docker Desktop, or pass -SkipIntegration."
    }
    if (-not ($running.Lines -contains "postgres" -and $running.Lines -contains "redis")) {
        Write-Host "Starting the PostgreSQL and Redis test containers."
        if ((Invoke-Native "docker" ($compose + @("up", "-d", "--wait"))) -ne 0) {
            throw "The test containers did not start."
        }
        $state.Started = $true
    }
    $state
}

function Restore-TestServices($State) {
    if (-not $State) { return }
    if ($State.Started) {
        Write-Host "Stopping the test containers."
        $null = Invoke-Native "docker" @("compose", "--env-file", $State.EnvFile, "-f", (Join-Path $repositoryRoot "docker-compose.test.yml"), "down")
    }
    foreach ($name in $State.Variables.Keys) {
        Set-Item -LiteralPath "Env:$name" -Value $State.Variables[$name]
    }
}

# Runs a script of this folder in a PowerShell process of its own, as CI does, so its exit code,
# working directory, and errors stay apart from this script.
function Invoke-Script([string]$Name, [string[]]$ArgumentList = @()) {
    $shell = (Get-Process -Id $PID).Path
    Invoke-Native $shell (@("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", (Join-Path $PSScriptRoot $Name)) + $ArgumentList)
}

. (Join-Path $PSScriptRoot 'ci/CheckWorkers.ps1')

function Invoke-IndependentChecks($Commands) {
    if ($Commands.Count -eq 0) { return }
    $limit = if ($Sequential) { 1 } else { 3 }
    $completed = @(Invoke-CheckWorkers $Commands $repositoryRoot $limit)
    if ($completed.Count -ne $Commands.Count) { throw 'Incomplete worker results.' }
    foreach ($check in $completed) {
        Write-Host ""
        Write-Host "== $($check.Name)"
        foreach ($line in $check.Lines) { Write-Host $line }
        $results.Add([pscustomobject]@{ Name = $check.Name; Passed = $check.Passed; Seconds = $check.Seconds })
    }
}

$results = New-Object System.Collections.Generic.List[object]
# Runs one check; the last value its action returns must be $true for the check to pass.
function Invoke-Check([string]$Name, [scriptblock]$Action, $Watch = [Diagnostics.Stopwatch]::StartNew()) {
    Write-Host ""
    Write-Host "== $Name"
    $passed = $false
    try {
        $output = @(& $Action)
        $passed = $output.Count -gt 0 -and $output[$output.Count - 1] -eq $true
    }
    catch {
        Write-Host "  $($_.Exception.Message)"
    }
    $results.Add([pscustomobject]@{ Name = $Name; Passed = $passed; Seconds = $watch.Elapsed.TotalSeconds })
    $passed
}

function Skip-Check([string]$Name, [string]$Reason) {
    $results.Add([pscustomobject]@{ Name = $Name; Passed = $null; Seconds = 0; Reason = $Reason })
}

Push-Location $repositoryRoot
$temporaryFiles = New-Object System.Collections.Generic.List[string]
$services = $null
$unityJob = $null
. (Join-Path $PSScriptRoot "ci/UnityCheck.ps1")
try {
    try {
        $projects = Get-Projects
    }
    catch {
        Write-Host "Result: the project files could not be read: $($_.Exception.Message)"
        exit 2
    }

    if ($VerifyRules) {
        if (Test-Rules $projects) {
            Write-Host "Result: the test selection rules cover every tracked file"
            exit 0
        }
        Write-Host "Result: fix the test selection rules in tools/Test-Changes.ps1"
        exit 1
    }

    if ($CiGate) {
        # Every doubt answers "run": the cost of a wrong "skip" is an unchecked merge.
        $gateFiles = @()
        try {
            $gateFiles = @(Get-GitLines @("diff", "--name-only", "--no-renames", $Base, "HEAD"))
        }
        catch {
            Write-Host "The changes from $Base to HEAD could not be read: $($_.Exception.Message)"
        }
        $gate = Get-CiGate $gateFiles
        Write-Host "Changes from $Base to HEAD: $($gateFiles.Count) files"
        foreach ($file in ($gateFiles | Select-Object -First 50)) {
            $rule = Find-Rule $file
            $reason = if (-not $rule) { "no rule matches it" } elseif ($rule.SkipsCi) { "no CI job reads it" } else { "CI checks it" }
            Write-Host "  $file ($reason)"
        }
        if ($gateFiles.Count -gt 50) { Write-Host "  ... and $($gateFiles.Count - 50) more" }
        Write-Host "Result: CI must $gate its jobs for these changes"
        Write-Output $gate
        exit 0
    }

    $paths = @($Path | ForEach-Object { "$_".Split(",") } | ForEach-Object { $_.Trim().Replace('\', '/') -replace '^\./', '' } | Where-Object { $_ })
    if ($paths.Count -gt 0) {
        $files = @($paths | Sort-Object -Unique)
        $source = "Given paths"
    }
    else {
        try {
            $mergeBase = @(Get-GitLines @("merge-base", "HEAD", $Base))[0]
            $files = @(@(Get-GitLines @("diff", "--name-only", "--no-renames", $mergeBase)) +
                @(Get-GitLines @("ls-files", "--others", "--exclude-standard")) | Sort-Object -Unique)
        }
        catch {
            Write-Host "Result: the changes against $Base could not be read: $($_.Exception.Message)"
            exit 2
        }
        $source = "Changes against $Base since $($mergeBase.Substring(0, 7))"
    }

    $selection = Get-Selection $projects $files
    if ($All) {
        Write-Host "Running the full quality gate (-All)."
    }
    elseif ($files.Count -eq 0) {
        Write-Host "Result: nothing changed against $Base, so there is nothing to check"
        exit 0
    }
    else {
        Write-Host "${source}: $($files.Count) files"
        $selection.Lines | ForEach-Object { Write-Host $_ }
    }

    $full = $selection.Full
    $tokens = $selection.Tokens
    $affected = @(Get-Dependents $projects @($selection.Owners))
    $testNames = @(if ($full -or $tokens.Contains("all-tests")) {
            $projects.Values | Where-Object { $_.IsTest } | ForEach-Object { $_.Name } | Sort-Object
        }
        else {
            @($affected | Where-Object { $projects[$_].IsTest }) +
            @($tokens | Where-Object { $_ -like "test:*" } | ForEach-Object { $_.Substring(5) }) | Sort-Object -Unique
        })
    $selectedVerifiers = @($verifiers | Where-Object { $full -or $tokens.Contains($_.Token) -or $affected -contains $_.Tool })
    # The test projects with PostgreSQL or Redis tests, which need the test services.
    $integrationProjects = @(Get-GitLines @("grep", "-l", "-E", "\[(PostgresIntegrationFact|RedisIntegrationFact)", "--", "tests") |
        ForEach-Object { $file = $_; $projects.Values | Where-Object { $_.IsTest -and $file.StartsWith($_.Directory, [StringComparison]::Ordinal) } } |
        ForEach-Object { $_.Name } | Sort-Object -Unique)
    $buildNames = @(@($affected) + @($testNames) + @($selectedVerifiers | ForEach-Object { $_.Tool }) | Sort-Object -Unique)
    $runUnity = $full -or $tokens.Contains("unity")
    $runDotNet = $full -or $buildNames.Count -gt 0
    $scripts = @(@(if ($full) { Get-GitLines @("ls-files", "*.ps1") }) + @($selection.Scripts) | Sort-Object -Unique)

    Write-Host ""
    Write-Host "Selected checks:"
    Write-Host "  the test selection rules"
    if ($full -or $tokens.Contains("gate-helpers")) { Write-Host "  quality gate helpers" }
    if ($full) { Write-Host "  the full quality gate" }
    if ($full) { Write-Host "  PowerShell syntax of every script" }
    elseif ($scripts.Count -gt 0) { Write-Host "  PowerShell syntax of the changed scripts: $($scripts -join ', ')" }
    if ($full -or $tokens.Contains("unity-restore")) { Write-Host "  Unity file restore" }
    if ($full -or $tokens.Contains("crowd")) { Write-Host "  client crowd helpers" }
    if ($full -or $tokens.Contains("load-lifecycle")) { Write-Host "  load run lifecycle" }
    if ($full -or $tokens.Contains("local-database")) { Write-Host "  local database import" }
    if ($full -or $tokens.Contains("art-views")) { Write-Host "  game view helpers" }
    if ($full -or $tokens.Contains("deps")) { Write-Host "  dependency policy" }
    if ($full -or $tokens.Contains("art")) { Write-Host "  art assets" }
    if ($full -or $tokens.Contains("blender-python")) { Write-Host "  art pipeline Python tests" }
    if ($tokens.Contains("ci-images")) { Write-Host "  CI image manifests" }
    if ($full -or $tokens.Contains("observability")) { Write-Host "  observability configuration" }
    if ($full -or $tokens.Contains("deploy")) { Write-Host "  deploy files" }
    if ($runDotNet) {
        $buildScope = if ($full) { "the solution" } else { "projects: $($buildNames -join ', ')" }
        Write-Host "  restore and build of $buildScope"
        if ($full) { Write-Host "  format of the solution" }
        elseif ($selection.FormatFiles.Count -gt 0) { Write-Host "  format of the changed C# files: $($selection.FormatFiles -join ', ')" }
    }
    foreach ($verifier in $selectedVerifiers) { Write-Host "  $($verifier.Name) verifier" }
    $integrationNames = @($testNames | Where-Object { $integrationProjects -contains $_ })
    if ($testNames.Count -gt 0) {
        Write-Host "  .NET tests: $($testNames -join ', ')"
        if ($integrationNames.Count -gt 0) {
            $scope = if ($SkipIntegration) { "skipped by -SkipIntegration; CI runs them" } else { "with PostgreSQL and Redis" }
            Write-Host "  integration tests in $($integrationNames -join ', ') ($scope)"
        }
    }
    if ($runUnity) {
        $unityScope = if ($SkipUnity) { " (skipped by -SkipUnity; CI runs them)" } else { "" }
        Write-Host "  Unity tests that hold in batchmode, as CI runs them"
        Write-Host "  Unity EditMode and PlayMode tests$unityScope"
    }
    if (-not ($full -or $scripts.Count -gt 0 -or $runDotNet -or $runUnity -or $tokens.Contains("gate-helpers") -or $tokens.Contains("deps") -or $tokens.Contains("art") -or $tokens.Contains("blender-python") -or $tokens.Contains("observability") -or $tokens.Contains("deploy") -or $tokens.Contains("crowd") -or $tokens.Contains("load-lifecycle") -or $tokens.Contains("local-database") -or $tokens.Contains("art-views"))) {
        Write-Host "  nothing else; no change can affect another check"
    }
    if ($Plan) {
        exit 0
    }

    if ($scripts.Count -gt 0) {
        $null = Invoke-Check "PowerShell syntax" {
            $broken = 0
            foreach ($scriptPath in $scripts) {
                $parsedTokens = $null
                $errors = $null
                $null = [Management.Automation.Language.Parser]::ParseFile((Join-Path $repositoryRoot $scriptPath), [ref]$parsedTokens, [ref]$errors)
                foreach ($parseError in @($errors)) {
                    Write-Host "  ${scriptPath}:$($parseError.Extent.StartLineNumber): $($parseError.Message)"
                    $broken++
                }
            }
            $broken -eq 0
        }
    }
    $null = Invoke-Check "Test selection rules" { Test-Rules $projects }
    if ($full -or $tokens.Contains("gate-helpers")) {
        $null = Invoke-Check "Quality gate helpers" { (Invoke-Script "ci/Test-QualityGate.ps1") -eq 0 }
    }
    if ($full -or $tokens.Contains("unity-restore")) {
        $null = Invoke-Check "Unity file restore" { (Invoke-Script "ci/Test-UnityCommon.ps1") -eq 0 }
    }
    if ($full -or $tokens.Contains("crowd")) {
        $null = Invoke-Check "Client crowd helpers" { (Invoke-Script "ci/Test-ClientCrowdCommon.ps1") -eq 0 }
    }
    if ($full -or $tokens.Contains("load-lifecycle")) {
        $null = Invoke-Check "Load run lifecycle" { (Invoke-Script "ci/Test-LoadLifecycle.ps1") -eq 0 }
    }
    if ($full -or $tokens.Contains("local-database")) {
        $null = Invoke-Check "Local database import" { (Invoke-Script "ci/Test-LocalDatabase.ps1") -eq 0 }
    }
    if ($full -or $tokens.Contains("art-views")) {
        $null = Invoke-Check "Game view helpers" { (Invoke-Script "ci/Test-ArtViews.ps1") -eq 0 }
    }
    $independent = @()
    foreach ($pair in @(
        @{ Token = "deps"; Name = "Dependency policy"; Script = "Verify-DependencyPolicy.ps1" },
        @{ Token = "art"; Name = "Art assets"; Script = "art/Verify-ArtAssets.ps1" }
    )) {
        if ($full -or $tokens.Contains($pair.Token)) {
            $independent += @{
                Name = $pair.Name
                Program = (Get-Process -Id $PID).Path
                Arguments = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", (Join-Path $PSScriptRoot $pair.Script))
            }
        }
    }
    Invoke-IndependentChecks $independent
    if ($full -or $tokens.Contains("blender-python")) {
        # Windows installs Python behind the py launcher; its python and python3 may be store stubs
        # that come first on the path.
        $python, $pythonArguments = if ($env:OS -ne "Windows_NT") { "python3", @() }
            elseif (Get-Command py -ErrorAction SilentlyContinue) { "py", @("-3") }
            else { "python", @() }
        $null = Invoke-Check "Art pipeline Python tests" {
            (Invoke-Native $python (@($pythonArguments) + @("-m", "unittest", "discover", "-s", (Join-Path $repositoryRoot "tools/art/blender/tests")))) -eq 0
        }
    }
    $monitoringArguments = @()
    if ($tokens.Contains("ci-images")) {
        $monitoringArguments = @("-PreferMirror")
        $null = Invoke-Check "CI image manifests" {
            $workflow = Get-Content -Raw -LiteralPath (Join-Path $repositoryRoot ".github/workflows/ci.yml")
            $images = [regex]::Matches($workflow, '(?m)^\s*(?:image:|driver-opts: image=)\s*(mirror\.gcr\.io/\S+)')
            if ($images.Count -lt 3) { throw "Expected the PostgreSQL, Redis and BuildKit images in the CI workflow." }
            foreach ($image in $images) {
                $reference = $image.Groups[1].Value
                Write-Host $reference
                if ((Invoke-Native "docker" @("buildx", "imagetools", "inspect", $reference, "--format", "{{.Manifest.Digest}}")) -ne 0) { return $false }
            }
            $true
        }
    }
    if ($full -or $tokens.Contains("observability")) {
        $null = Invoke-Check "Observability configuration" { (Invoke-Script "Verify-Observability.ps1" $monitoringArguments) -eq 0 }
    }
    if ($full -or $tokens.Contains("deploy")) {
        $null = Invoke-Check "Deploy files" { (Invoke-Script "Verify-Deployment.ps1") -eq 0 }
    }

    if ($runDotNet) {
        $buildTarget = if ($full) { Join-Path $repositoryRoot "Mmorpg.slnx" } else { New-SolutionFilter $projects $buildNames "build" }
        if (-not $full) { $temporaryFiles.Add($buildTarget) }
        $built = Invoke-Check "Restore" { (Invoke-Native "dotnet" @("restore", $buildTarget, "--locked-mode")) -eq 0 }
        $independent = @()
        if ($built) {
            if ($full -or $selection.FormatFiles.Count -gt 0) {
                $arguments = @("format", $buildTarget, "--verify-no-changes", "--no-restore")
                if (-not $full) { $arguments += @("--include") + @($selection.FormatFiles) }
                $independent += @{ Name = "Format"; Program = "dotnet"; Arguments = $arguments }
            }
            $built = Invoke-Check "Build" { (Invoke-Native "dotnet" @("build", $buildTarget, "--configuration", "Release", "--no-restore")) -eq 0 }
        }
        foreach ($verifier in $selectedVerifiers) {
            $name = "Verify $($verifier.name)"
            if (-not $built) { Skip-Check $name "the build failed"; continue }
            $projectPath = $projects[$verifier.Tool].Path
            $independent += @{
                Name = $name
                Program = "dotnet"
                Arguments = @("run", "--project", $projectPath, "--configuration", "Release", "--no-build", "--", "--verify")
            }
        }
        Invoke-IndependentChecks $independent
        if ($testNames.Count -gt 0) {
            if (-not $built) {
                Skip-Check ".NET tests" "the build failed"
            }
            else {
                # Unity can run the content compilers. Wait for the Release build before
                # overlapping the two suites, and never let this worker own test services.
                if ($runUnity -and -not $SkipUnity -and -not $Sequential) {
                    $unityWatch = [Diagnostics.Stopwatch]::StartNew()
                    $unityJob = Start-UnityCheck $PSScriptRoot
                }
                $null = Invoke-Check ".NET tests" {
                    if (-not $SkipIntegration -and $integrationNames.Count -gt 0) { $script:services = Initialize-TestServices }
                    $testTarget = New-SolutionFilter $projects $testNames "tests"
                    $temporaryFiles.Add($testTarget)
                    foreach ($name in $testNames) {
                        $previous = Join-Path $repositoryRoot "TestResults\$name\test-results.trx"
                        if (Test-Path -LiteralPath $previous) { Remove-Item -LiteralPath $previous -ErrorAction Stop }
                    }
                    $arguments = @("test", $testTarget, "--configuration", "Release", "--no-build", "--logger", "trx;LogFileName=test-results.trx")
                    # The Benchmark category runs only from its own script, as in CI.
                    $arguments += @("--filter", $(if ($SkipIntegration) { "Category!=Integration&Category!=Benchmark" } else { "Category!=Benchmark" }))
                    $passed = (Invoke-Native "dotnet" $arguments) -eq 0
                    # A skipped integration test means a missing service, so it fails like in CI.
                    $verificationExit = Invoke-Script "Verify-TestResults.ps1" @("-Projects", ($testNames -join ","))
                    if ($verificationExit -ne 0) { $passed = $false }
                    $passed
                }
            }
        }
    }

    if ($runUnity) {
        # CI runs the suites headless, where Unity never evokes WaitForEndOfFrame, while the Editor
        # does, so a test that yields it passes in the Editor and fails in CI. It also runs them
        # without a graphics device, where a render texture cannot be made and the error it logs
        # fails the test. Opening a utility window also needs a graphics device.
        $null = Invoke-Check "Unity batchmode rules" {
            $testsOk = $true
            foreach ($test in Get-ChildItem -LiteralPath (Join-Path $repositoryRoot "src/Client/Assets/Tests") -Recurse -Filter *.cs) {
                $text = Get-Content -Raw -LiteralPath $test.FullName
                if ($text -match 'new\s+(UnityEngine\.)?WaitForEndOfFrame\s*\(') {
                    Write-Host "  $($test.FullName) yields WaitForEndOfFrame, which batchmode never evokes; yield null instead."
                    $testsOk = $false
                }
                if ($text -match '\.\s*ShowUtility\s*\(') {
                    Write-Host "  $($test.FullName) opens a utility window. Test the controls without a graphics device."
                    $testsOk = $false
                }
            }
            $textureOffenders = @(Get-ChildItem -LiteralPath (Join-Path $repositoryRoot "src/Client/Assets/Scripts") -Recurse -Filter *.cs |
                Where-Object {
                    $text = Get-Content -Raw -LiteralPath $_.FullName
                    $text -match 'new\s+(UnityEngine\.)?RenderTexture\s*\(' -and $text -notmatch 'GraphicsDeviceType\.Null'
                })
            foreach ($offender in $textureOffenders) {
                Write-Host "  $($offender.FullName) makes a RenderTexture without checking SystemInfo.graphicsDeviceType against GraphicsDeviceType.Null, which headless runs have."
            }
            $testsOk -and $textureOffenders.Count -eq 0
        }
    }
    if ($runUnity -and -not $SkipUnity) {
        if (-not $unityJob) { $unityWatch = [Diagnostics.Stopwatch]::StartNew() }
        $null = Invoke-Check "Unity tests" {
            if ($unityJob) { return (Receive-UnityCheck $unityJob) }
            $exitCode = Invoke-Script "Run-UnityEditorTests.ps1"
            if ($exitCode -eq 3) {
                Write-Host "  No Editor has this checkout open, so the suites run headless; a checkout without a Library imports it first."
                $exitCode = Invoke-Script "Run-UnityTests.ps1"
            }
            $exitCode -eq 0
        } $unityWatch
        if ($unityJob -and $unityJob.PSBeginTime -and $unityJob.PSEndTime) {
            # A faster Unity job can have finished long before .NET returned.
            $results[-1].Seconds = ($unityJob.PSEndTime - $unityJob.PSBeginTime).TotalSeconds
        }
    }
}
finally {
    if ($unityJob) { Close-UnityCheck $unityJob }
    Restore-TestServices $services
    foreach ($file in $temporaryFiles) { Remove-Item -LiteralPath $file -ErrorAction SilentlyContinue }
    Pop-Location
}

if (Get-Variable -Name observation -Scope 1 -ErrorAction SilentlyContinue) {
    $observation.checks = $results.ToArray()
}
if ($results.Count -eq 0) {
    Write-Host "Result: no check is needed for these changes"
    exit 0
}
Write-Host ""
Write-Host "Summary:"
foreach ($result in $results) {
    $state = if ($null -eq $result.Passed) { "skipped" } elseif ($result.Passed) { "passed" } else { "FAILED" }
    $detail = if ($null -eq $result.Passed) { "($($result.Reason))" } else { "{0,5:N0} s" -f $result.Seconds }
    Write-Host ("  {0,-7} {1,-30} {2}" -f $state, $result.Name, $detail)
}
$failedChecks = @($results | Where-Object { $_.Passed -ne $true })
if ($failedChecks.Count -gt 0) {
    Write-Host "Result: $($failedChecks.Count) of $($results.Count) checks failed or did not run"
    exit 1
}
Write-Host "Result: every one of $($results.Count) selected checks passed"
exit 0
