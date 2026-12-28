# Checks tools/LocalDatabase.ps1, which decides what a start of the local stack does to .env and to the
# database of a game from before DirectoryService, without Docker, a database or an .env file.
#
# Exit codes: 0 every case holds, 1 a case failed.
$ErrorActionPreference = "Stop"
$tools = Split-Path -Parent $PSScriptRoot
. (Join-Path $tools "LocalStackCommon.ps1")
. (Join-Path $tools "DeployStackCommon.ps1")
. (Join-Path $tools "LocalDatabase.ps1")

$root = Join-Path ([IO.Path]::GetTempPath()) ("local-database-test-" + [Guid]::NewGuid().ToString("N"))
$failures = @()

# The progress lines are not part of the cases.
function Write-Step([string]$Message) { }

function Assert-Equal([string]$Case, $Expected, $Actual) {
    if ("$Expected" -cne "$Actual") {
        $script:failures += "${Case}: expected '$Expected', got '$Actual'."
    }
}

function Assert-Match([string]$Case, [string]$Pattern, [string]$Actual) {
    if ($Actual -notmatch $Pattern) {
        $script:failures += "${Case}: '$Actual' does not match '$Pattern'."
    }
}

function Get-Failure([scriptblock]$Action) {
    try { $null = & $Action; "" } catch { $_.Exception.Message }
}

function New-State([bool]$HasAccounts, [bool]$HasMovedTables, [string]$ImportedGame, [bool]$IsRecent = $true) {
    [pscustomobject]@{ Game = "game"; HasAccounts = $HasAccounts; HasMovedTables = $HasMovedTables; ImportedGame = $ImportedGame; IsRecent = $IsRecent; HasCharacters = $true; DirectoryHasAccounts = -not $HasAccounts }
}

function Get-SettingNames([string[]]$Lines) {
    ($Lines | ForEach-Object { ($_ -split '=', 2)[0] }) -join ' '
}

try {
    $null = New-Item -ItemType Directory -Force $root

    # Settings are read by the rules of the services.
    $settings = "# A=comment`r`nexport A=1`nb:c = `"two # 2`"`nB__C=3 # note`nEmpty=`n"
    Assert-Equal "a setting" "1" (Get-LocalSetting $settings "A")
    Assert-Equal "the last one wins, by either spelling" "3" (Get-LocalSetting $settings "B__C")
    Assert-Equal "a missing setting" $true ($null -eq (Get-LocalSetting $settings "D"))
    Assert-Equal "an empty setting is there" $false ($null -eq (Get-LocalSetting $settings "Empty"))

    # A file from before gets what it lacks, once, and one secret under both of its names.
    $all = "Social__ServiceKey Operator__ServiceKey ConnectionStrings__Directory ConnectionStrings__Social Directory__Secret ServiceAuthentication__ShardGroups__group-1"
    $added = @(Get-MissingLocalSettings "POSTGRES_DB=game")
    Assert-Equal "every missing setting" $all (Get-SettingNames $added)
    $complete = $added -join "`n"
    Assert-Equal "nothing twice" 0 @(Get-MissingLocalSettings $complete).Count
    Assert-Equal "one secret" (Get-LocalSetting $complete "Directory__Secret") (Get-LocalSetting $complete "ServiceAuthentication__ShardGroups__group-1")
    foreach ($database in $ProvisionedDatabases) {
        $connection = Get-LocalSetting $complete "ConnectionStrings__$($database.Setting)"
        Assert-Equal "the password of $($database.Name)" 48 "$(Get-ProvisionedPassword $connection $database.Name)".Length
        Assert-Equal "the name of $($database.Name)" $database.Name (Get-LocalDatabaseName $connection)
    }

    # The second group gets its settings only when it is asked for.
    $second = @(Get-MissingLocalSettings $complete 2)
    Assert-Equal "the settings of the second group" "LOCAL_GROUP_2_SECRET ConnectionStrings__Group2" (Get-SettingNames $second)
    Assert-Equal "the second group once" 0 @(Get-MissingLocalSettings "$complete`n$($second -join "`n")" 2).Count
    Assert-Equal "the password of the second group" 48 "$(Get-ProvisionedPassword (Get-LocalSetting ($second -join "`n") "ConnectionStrings__Group2") "shooter_group_2")".Length

    $old = "Social:ServiceKey=kept`nConnectionStrings__Social=Host=db.example;Database=mine`nServiceAuthentication__ShardGroups__group-1=known"
    $added = @(Get-MissingLocalSettings $old)
    Assert-Equal "only what is missing" "Operator__ServiceKey ConnectionStrings__Directory Directory__Secret" (Get-SettingNames $added)
    Assert-Equal "the known secret" "known" (Get-LocalSetting ($added -join "`n") "Directory__Secret")
    Assert-Match "two secrets that differ" "same value" (Get-Failure { Get-MissingLocalSettings "$complete`nDirectory__Secret=other" })
    Assert-Equal "a connection of the user's own" "" (Get-ProvisionedPassword "Host=db.example;Database=mine" "shooter_social")

    # Only a database of the local container is looked into.
    foreach ($case in @(
        @("Host=127.0.0.1;Port=5432;Database=game;Username=u;Password=p", "game"),
        @("Server=localhost; Database=game", "game"),
        @("Host=127.0.0.1;Port=15432;Database=game", ""),
        @("Host=db.example;Database=game", ""),
        @("Host=127.0.0.1;Database=a b", ""),
        @("", ""))) {
        Assert-Equal "the database of '$($case[0])'" $case[1] (Get-LocalDatabaseName $case[0])
    }

    # The decision.
    Assert-Equal "a new game" "none" (Get-DirectoryImportDecision (New-State $false $false ""))
    Assert-Equal "a game from before" "import" (Get-DirectoryImportDecision (New-State $true $false ""))
    Assert-Equal "a stop between the two commits" "import" (Get-DirectoryImportDecision (New-State $true $false "game"))
    Assert-Equal "just imported" "none" (Get-DirectoryImportDecision (New-State $false $true "game"))
    Assert-Equal "imported long ago" "none" (Get-DirectoryImportDecision (New-State $false $false "game"))
    Assert-Equal "taken in by a directory that is gone" "refuse" (Get-DirectoryImportDecision (New-State $false $true ""))
    Assert-Equal "taken in by the directory of another game" "refuse" (Get-DirectoryImportDecision (New-State $false $true "other"))

    # The order of the steps, and where a start stops. Every fake writes its name.
    $dumpFile = Join-Path $root "game.dump"
    [IO.File]::WriteAllText($dumpFile, "dump")
    $emptyFile = Join-Path $root "empty.dump"
    [IO.File]::WriteAllText($emptyFile, "")
    $script:calls = @()
    $script:state = $null
    function New-Steps($State, [hashtable]$Replaced = @{}) {
        $script:calls = @()
        $script:state = $State
        $steps = @{
            ReadState = { $script:state }
            FindRunning = { }
            Dump = { $script:calls += "dump"; $dumpFile }
            MigrateGame = { $script:calls += "migrate-game"; $script:state.IsRecent = $true }
            MigrateDirectory = { $script:calls += "migrate-directory" }
            Import = { $script:calls += "import"; $script:state = New-State $false $true "game" }
        }
        foreach ($name in $Replaced.Keys) { $steps[$name] = $Replaced[$name] }
        $steps
    }

    $steps = New-Steps (New-State $true $false "")
    Assert-Equal "an import" "" (Get-Failure { Invoke-DirectoryImport $steps })
    Assert-Equal "the steps of an import" "dump migrate-directory import" "$calls"
    $script:calls = @()
    Assert-Equal "a second start" "" (Get-Failure { Invoke-DirectoryImport $steps })
    Assert-Equal "a second start does nothing" "" "$calls"

    # Characters without a single account are what a lost directory looks like. A new game has neither.
    $state = New-State $false $false ""
    Assert-Equal "no warning for a game that works" "" "$(Invoke-DirectoryImport (New-Steps $state) 3>&1)"
    $state.DirectoryHasAccounts = $false
    Assert-Match "a lost directory" "nobody can play them" "$(Invoke-DirectoryImport (New-Steps $state) 3>&1)"
    $state.HasCharacters = $false
    Assert-Equal "no warning for a new game" "" "$(Invoke-DirectoryImport (New-Steps $state) 3>&1)"

    $steps = New-Steps (New-State $true $false "" $false)
    Assert-Equal "an older game" "" (Get-Failure { Invoke-DirectoryImport $steps })
    Assert-Equal "the steps of an older game" "dump migrate-game migrate-directory import" "$calls"
    $steps = New-Steps (New-State $true $false "" $false) @{ MigrateGame = { $script:calls += "migrate-game" } }
    Assert-Match "a game that cannot be migrated" "did not reach .*game\.dump.*The Import Of A Game" (Get-Failure { Invoke-DirectoryImport $steps })
    Assert-Equal "and is not imported" "dump migrate-game" "$calls"

    $steps = New-Steps (New-State $false $true "")
    Assert-Match "a refusal" "another directory's database.*The Import Of A Game" (Get-Failure { Invoke-DirectoryImport $steps })
    Assert-Equal "a refusal does nothing" "" "$calls"
    $steps = New-Steps (New-State $true $false "") @{ FindRunning = { "GameService (PID 7)" } }
    Assert-Match "a running game" "still runs: GameService \(PID 7\).*Nothing was changed" (Get-Failure { Invoke-DirectoryImport $steps })
    Assert-Equal "a running game is left alone" "" "$calls"

    # Nothing goes on without a dump.
    foreach ($case in @(
        @{ Name = "a dump that failed"; Dump = { throw "pg_dump failed." }; Message = "pg_dump failed" },
        @{ Name = "no dump"; Dump = { }; Message = "no dump" },
        @{ Name = "a dump that is not there"; Dump = { Join-Path $root "gone.dump" }; Message = "no dump" },
        @{ Name = "an empty dump"; Dump = { $emptyFile }; Message = "no dump" })) {
        $steps = New-Steps (New-State $true $false "" $false) @{ Dump = $case.Dump }
        Assert-Match $case.Name $case.Message (Get-Failure { Invoke-DirectoryImport $steps })
        Assert-Equal "$($case.Name) stops the start" "" "$calls"
    }

    # A tool that starts the services itself leaves both to LocalStack.ps1.
    $complete = "ConnectionStrings__Postgres=Host=127.0.0.1;Database=game`nConnectionStrings__Directory=Host=localhost;Port=5432;Database=directory`nConnectionStrings__Social=x`nSocial__ServiceKey=x`nOperator__ServiceKey=x`nDirectory__Secret=x`nServiceAuthentication__ShardGroups__group-1=x"
    Assert-Equal "a complete file" "" (Get-Failure { Assert-LocalSettingsComplete $complete })
    $lacking = Get-Failure { Assert-LocalSettingsComplete ($complete -replace "Directory__Secret=x`n", "") }
    Assert-Match "a file without the group's secret" "lacks Directory__Secret\. Run \./tools/LocalStack\.ps1" $lacking
    Assert-Equal "moved accounts" "" (Get-Failure { Assert-LocalAccountsMoved (New-State $false $true "game") })
    Assert-Match "accounts that have not moved" "LocalStack\.ps1 once" (Get-Failure { Assert-LocalAccountsMoved (New-State $true $false "") })
    Assert-Match "accounts of another directory" "LocalStack\.ps1 once" (Get-Failure { Assert-LocalAccountsMoved (New-State $false $true "") })
    $names = "ConnectionStrings__Postgres", "ConnectionStrings__Directory"
    $given = $names | ForEach-Object { [Environment]::GetEnvironmentVariable($_) }
    try {
        $names | ForEach-Object { [Environment]::SetEnvironmentVariable($_, $null) }
        $connections = Get-LocalConnections $complete
        Assert-Equal "both databases" "game directory" "$($connections.Game) $($connections.Directory)"
        [Environment]::SetEnvironmentVariable($names[1], "Host=db.example.test;Database=directory")
        Assert-Equal "a directory elsewhere" "game " "$((Get-LocalConnections $complete).Game) $((Get-LocalConnections $complete).Directory)"
    }
    finally {
        foreach ($i in 0, 1) { [Environment]::SetEnvironmentVariable($names[$i], $given[$i]) }
    }

    # Nothing of a call's environment stays in the shell, not even as an empty value, which would go
    # before .env at the next start.
    $names = "TRIAL_ABSENT__group-1", "TRIAL_PRESENT"
    try {
        $env:TRIAL_PRESENT = "before"
        $during = Invoke-WithEnvironment @{ $names[0] = "a"; $names[1] = "b" } { "$([Environment]::GetEnvironmentVariable($names[0]))$($env:TRIAL_PRESENT)" }
        Assert-Equal "the environment of a call" "ab" $during
        Assert-Equal "a variable that was not there" $false (Test-Path -LiteralPath "Env:$($names[0])")
        Assert-Equal "a variable that was there" "before" $env:TRIAL_PRESENT
    }
    finally {
        foreach ($name in $names) { Set-Item -LiteralPath "Env:$name" -Value $null }
    }

    # A step that fails names the dump, and the next start goes on where this one stopped.
    foreach ($step in "MigrateDirectory", "Import") {
        $steps = New-Steps (New-State $true $false "") @{ $step = { throw "It failed." } }
        Assert-Match "$step fails" "It failed\..*game\.dump.*The Import Of A Game" (Get-Failure { Invoke-DirectoryImport $steps })
        $steps = New-Steps $script:state
        Assert-Equal "the start after a failed $step" "" (Get-Failure { Invoke-DirectoryImport $steps })
        Assert-Equal "the steps after a failed $step" "dump migrate-directory import" "$calls"
    }
    $steps = New-Steps (New-State $true $false "") @{ Import = { } }
    Assert-Match "an import that moved nothing" "still in the game's database" (Get-Failure { Invoke-DirectoryImport $steps })

    # The dump itself, with a docker that this script plays.
    function Invoke-LocalDocker([string[]]$ArgumentList, [string]$InputText = "") {
        $script:commands += "$ArgumentList"
        $answer = [pscustomobject]@{ ExitCode = 0; Lines = @(); Errors = "" }
        if ("$ArgumentList" -match 'pg_dump') { $answer.ExitCode = $docker.DumpExit }
        elseif ("$ArgumentList" -match 'pg_restore') { $answer.ExitCode = $docker.ListExit }
        elseif ("$ArgumentList" -match 'stat -c') { $answer.Lines = @("$($docker.Size)") }
        elseif ($ArgumentList[0] -eq "cp") {
            $answer.ExitCode = $docker.CopyExit
            [IO.File]::WriteAllText($ArgumentList[-1], "x" * $docker.Copied)
        }
        $answer
    }
    $server = @{ Exec = @("exec"); Copy = @("cp"); Container = "postgres" }
    $folder = Join-Path $root "backups"
    $good = @{ DumpExit = 0; ListExit = 0; CopyExit = 0; Size = 40; Copied = 40 }
    foreach ($fault in @(
        @{ DumpExit = 1 }, @{ ListExit = 1 }, @{ CopyExit = 1 }, @{ Copied = 39 }, @{ Size = 0; Copied = 0 })) {
        $docker = $good.Clone()
        foreach ($key in $fault.Keys) { $docker[$key] = $fault[$key] }
        $script:commands = @()
        $name = ($fault.Keys | Sort-Object) -join ' '
        Assert-Match "a dump with a wrong $name" "." (Get-Failure { Save-LocalDatabaseDump $server "game" $folder "game.dump" })
        Assert-Equal "nothing is left of a dump with a wrong $name" 0 @(Get-ChildItem -LiteralPath $folder).Count
        Assert-Match "the container is cleaned after a wrong $name" "rm -f /tmp/game\.dump$" $commands[-1]
    }
    $docker = $good
    $path = Save-LocalDatabaseDump $server "game" $folder "game.dump"
    Assert-Equal "a complete dump" 40 (Get-Item -LiteralPath $path).Length
    Assert-Match "a dump is never replaced" "already there" (Get-Failure { Save-LocalDatabaseDump $server "game" $folder "game.dump" })

    # What this script says about the import is what DirectoryService does.
    $import = [IO.File]::ReadAllText((Join-Path $tools "../src/Server/DirectoryService/Database/GameDatabaseImport.cs"))
    Assert-Match "the last shared migration" "LastSharedMigration = `"$LastSharedMigration`"" $import
    Assert-Match "the section of the document" "(?m)^### The Import Of A Game\r?$" ([IO.File]::ReadAllText((Join-Path $tools "../docs/GAME_SERVICE_MODULES.md")))
}
finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Host "  $_" }
    Write-Host "Result: $($failures.Count) case(s) of tools/LocalDatabase.ps1 failed"
    exit 1
}
Write-Host "Result: tools/LocalDatabase.ps1 holds every case"
exit 0
