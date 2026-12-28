# What tools/LocalStack.ps1 does to the local databases and to .env before the services start: the
# settings that are missing, the databases of DirectoryService and SocialService, and the import of a
# game from before DirectoryService had a database of its own. Dot-source it after
# LocalStackCommon.ps1 and DeployStackCommon.ps1. tools/ci/Test-LocalDatabase.ps1 checks it without
# Docker.
#
# $Server names how a command reaches PostgreSQL: Exec and Copy are the docker arguments up to the
# container, and Container is its name in a copy. No function prints a value of .env.

# GameDatabaseImport.LastSharedMigration of DirectoryService: the import takes no older game.
$script:LastSharedMigration = "202612251511_play_login_index"

$script:ImportHelp = "docs/GAME_SERVICE_MODULES.md describes what to do under The Import Of A Game."

# The services that have a database of their own beside the game's.
$script:ProvisionedDatabases = @(
    @{ Setting = "Directory"; Name = "shooter_directory"; Script = "deploy/provision-directory.sql"; Password = "DIRECTORY_DB_PASSWORD" }
    @{ Setting = "Social"; Name = "shooter_social"; Script = "deploy/provision-social.sql"; Password = "SOCIAL_DB_PASSWORD" }
)

# The database of the second Shard Group, which a stack has only when it is asked for.
$script:SecondGroupDatabase = @{ Setting = "Group2"; Name = "shooter_group_2"; Script = "deploy/provision-group-2.sql"; Password = "GROUP_2_DB_PASSWORD" }

function Get-ProvisionedDatabases([int]$ShardGroups = 1) {
    $script:ProvisionedDatabases
    if ($ShardGroups -gt 1) { $script:SecondGroupDatabase }
}

# The text after the equals sign of a setting, or $null when the file does not name it. The rules are
# those of DotEnvConfigurationExtensions: two underscores or a colon, any case, and the last one wins.
function Get-LocalSettingText([string]$Settings, [string]$Name) {
    $found = $null
    foreach ($line in $Settings -split "`r?`n") {
        $line = $line.Trim() -creplace '^export ', ''
        $separator = $line.IndexOf('=')
        if ($line.StartsWith('#') -or $separator -le 0) { continue }
        if ($line.Substring(0, $separator).Trim().Replace('__', ':') -eq $Name.Replace('__', ':')) {
            $found = $line.Substring($separator + 1).Trim()
        }
    }
    $found
}

function Get-LocalSetting([string]$Settings, [string]$Name) {
    $text = Get-LocalSettingText $Settings $Name
    if ($null -eq $text) { return $null }
    if ($text -match '^"(.*)"$' -or $text -match "^'(.*)'$") { return $Matches[1] }
    ($text -replace ' #.*$', '').TrimEnd()
}

# The lines that a file from before lacks. A setting that is there stays as it is.
function Get-MissingLocalSettings([string]$Settings, [int]$ShardGroups = 1) {
    if ($null -eq (Get-LocalSettingText $Settings "Social__ServiceKey")) {
        "Social__ServiceKey=$(New-DeployRandomSecret)"
    }
    if ($null -eq (Get-LocalSettingText $Settings "Operator__ServiceKey")) {
        "Operator__ServiceKey=$(New-DeployRandomSecret)"
    }
    if ($ShardGroups -gt 1 -and $null -eq (Get-LocalSettingText $Settings "LOCAL_GROUP_2_SECRET")) {
        "LOCAL_GROUP_2_SECRET=$(New-DeployRandomSecret)"
    }
    foreach ($database in Get-ProvisionedDatabases $ShardGroups) {
        if ($null -eq (Get-LocalSettingText $Settings "ConnectionStrings__$($database.Setting)")) {
            "ConnectionStrings__$($database.Setting)=Host=127.0.0.1;Port=5432;Database=$($database.Name);Username=$($database.Name);Password=$(New-DeployRandomSecret)"
        }
    }

    # One secret under two names: GameService shows it, and DirectoryService knows whose it is.
    $shown = Get-LocalSettingText $Settings "Directory__Secret"
    $known = Get-LocalSettingText $Settings "ServiceAuthentication__ShardGroups__group-1"
    if ($null -ne $shown -and $null -ne $known) {
        if ((Get-LocalSetting $Settings "Directory__Secret") -cne (Get-LocalSetting $Settings "ServiceAuthentication__ShardGroups__group-1")) {
            throw "Directory__Secret and ServiceAuthentication__ShardGroups__group-1 in .env must have the same value."
        }
        return
    }
    $secret = if ($null -ne $shown) { $shown } elseif ($null -ne $known) { $known } else { New-DeployRandomSecret }
    if ($null -eq $shown) { "Directory__Secret=$secret" }
    if ($null -eq $known) { "ServiceAuthentication__ShardGroups__group-1=$secret" }
}

# The password of a connection that Get-MissingLocalSettings wrote, or $null for one of the user's own,
# whose database this script leaves alone.
function Get-ProvisionedPassword([string]$Connection, [string]$Name) {
    if ($Connection -match "^Host=127\.0\.0\.1;Port=5432;Database=$Name;Username=$Name;Password=([a-f0-9]{32,})$") { $Matches[1] }
}

# The database that a connection names in the local PostgreSQL container, or $null when it goes elsewhere.
function Get-LocalDatabaseName([string]$Connection) {
    $values = @{}
    foreach ($pair in $Connection -split ';') {
        $name, $value = $pair -split '=', 2
        if ($null -ne $value) { $values[$name.Trim().ToLowerInvariant()] = $value.Trim() }
    }
    $address = if ($values.ContainsKey('host')) { $values['host'] } else { $values['server'] }
    $port = if ($values.ContainsKey('port')) { $values['port'] } else { '5432' }
    if ($address -in '127.0.0.1', 'localhost' -and $port -eq '5432' -and $values['database'] -match '^[A-Za-z0-9_-]+$') {
        $values['database']
    }
}

# Runs docker with a text as its input, and returns the exit code and the lines of its output.
function Invoke-LocalDocker([string[]]$ArgumentList, [string]$InputText = "") {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $output = @($InputText | & docker @ArgumentList 2>&1)
        [pscustomobject]@{
            ExitCode = $LASTEXITCODE
            Lines = @($output | Where-Object { $_ -isnot [Management.Automation.ErrorRecord] } | ForEach-Object { "$_".Trim() } | Where-Object { $_ })
            Errors = (@($output | Where-Object { $_ -is [Management.Automation.ErrorRecord] } | ForEach-Object { "$_".Trim() }) -join " ")
        }
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
}

# Runs a psql script in a database of the container, or in the one that the container was made with.
function Invoke-LocalSql([hashtable]$Server, [string]$Database, [string]$Script, [string[]]$Variables = @()) {
    $passed = @($Variables | ForEach-Object { "-e"; $_ })
    $target = if ($Database) { $Database } else { '$POSTGRES_DB' }
    $command = 'psql -X -q -A -t -v ON_ERROR_STOP=1 -U $POSTGRES_USER -d ' + $target
    # psql takes the carriage return of a Windows line as a part of its commands.
    $result = Invoke-LocalDocker (@($Server.Exec) + $passed + @($Server.Container, "sh", "-c", $command)) $Script.Replace("`r", "")
    if ($result.ExitCode -ne 0) { throw "PostgreSQL did not answer as it should: $($result.Errors)" }
    $result.Lines
}

# Whether a login of Get-ProvisionedPassword opens its database with that password. PostgreSQL asks for
# it at the container's own address, and never at its socket.
function Test-LocalLogin([hashtable]$Server, [string]$Name, [string]$Password) {
    $result = Invoke-WithEnvironment @{ PGPASSWORD = $Password } {
        $command = 'psql -X -q -A -t -w -h $(hostname) -U ' + "$Name -d $Name -c 'select 1'"
        Invoke-LocalDocker (@($Server.Exec) + @("-e", "PGPASSWORD", $Server.Container, "sh", "-c", $command))
    }
    if ($result.ExitCode -ne 0 -and $result.Errors -notmatch 'authentication failed') { throw "PostgreSQL did not answer as it should: $($result.Errors)" }
    $result.ExitCode -eq 0
}

# What both databases say about where the accounts are.
function Read-DirectoryImportState([hashtable]$Server, [string]$Game, [string]$Directory) {
    $answer = @(Invoke-LocalSql $Server $Game @"
select to_regclass('public.accounts') is not null as has_table,
    to_regclass('public.schema_migrations') is not null as has_history,
    to_regclass('moved_to_directory.accounts') is not null as has_moved,
    to_regclass('public.characters') is not null as has_character_table \gset
\set has_accounts f
\set has_characters f
\set is_recent f
\if :has_table
select exists (select 1 from public.accounts) as has_accounts \gset
\endif
\if :has_character_table
select exists (select 1 from public.characters) as has_characters \gset
\endif
\if :has_history
select exists (select 1 from public.schema_migrations where id = '$($script:LastSharedMigration)') as is_recent \gset
\endif
\echo :has_accounts :has_moved :is_recent :has_characters
"@)
    if ($answer.Count -ne 1 -or $answer[0] -cnotmatch '^([tf]) ([tf]) ([tf]) ([tf])$') { throw "The game's database did not say where its accounts are." }
    $state = @{ Game = $Game; HasAccounts = $Matches[1] -ceq 't'; HasMovedTables = $Matches[2] -ceq 't'; IsRecent = $Matches[3] -ceq 't'; HasCharacters = $Matches[4] -ceq 't' }
    $taken = @(Invoke-LocalSql $Server $Directory @'
select to_regclass('public.directory_imports') is not null as has_table,
    to_regclass('public.accounts') is not null as has_account_table \gset
\set has_accounts f
\if :has_account_table
select exists (select 1 from public.accounts) as has_accounts \gset
\endif
\echo :has_accounts
\if :has_table
select game_database from public.directory_imports;
\endif
'@)
    $state.DirectoryHasAccounts = $taken[0] -ceq 't'
    $state.ImportedGame = if ($taken.Count -gt 1) { $taken[1] } else { $null }
    [pscustomobject]$state
}

# What a start has to do about the accounts:
#   none    they are in the directory's database, or there are none yet
#   import  they are in the game's database, also when an earlier start stopped half way
#   refuse  they are set aside in the game's database, and this directory did not take them in. The
#           next start of GameService would drop them
function Get-DirectoryImportDecision($State) {
    if ($State.HasAccounts) { return "import" }
    if ($State.HasMovedTables -and $State.ImportedGame -cne $State.Game) { return "refuse" }
    "none"
}

# The connections of both databases and their names in the local container. A name is $null for a
# database of the user's own.
function Get-LocalConnections([string]$Settings) {
    $connections = @{}
    foreach ($name in "Postgres", "Directory") {
        # As for the services, a variable of the environment goes before the file.
        $given = [Environment]::GetEnvironmentVariable("ConnectionStrings__$name")
        $connections[$name] = if ($given) { $given } else { Get-LocalSetting $Settings "ConnectionStrings__$name" }
    }
    [pscustomobject]@{
        Postgres = $connections.Postgres
        Game = Get-LocalDatabaseName $connections.Postgres
        Directory = Get-LocalDatabaseName $connections.Directory
    }
}

function New-LocalServer([string]$Root) {
    $compose = @("compose", "-f", (Join-Path $Root "docker-compose.yml"))
    @{ Exec = $compose + @("exec", "-T"); Copy = $compose + @("cp"); Container = "postgres" }
}

# A tool that starts the services itself, often in a worktree with a copy of .env, neither completes
# that file nor moves accounts: LocalStack.ps1 does both, once and with a dump.
function Assert-LocalSettingsComplete([string]$Settings) {
    $missing = @(Get-MissingLocalSettings $Settings | ForEach-Object { ($_ -split '=', 2)[0] })
    if ($missing.Count -gt 0) {
        throw ".env lacks $($missing -join ', '). Run ./tools/LocalStack.ps1 once in the checkout that owns the file, which adds them."
    }
}

function Assert-LocalAccountsMoved($State) {
    if ((Get-DirectoryImportDecision $State) -ne "none") {
        throw "The accounts are not in the directory's database yet. Run ./tools/LocalStack.ps1 once, which writes a dump and moves them."
    }
}

# Checks, for such a tool, that both databases are ready for DirectoryService and GameService. The
# containers run already.
function Confirm-LocalDatabases([string]$Root) {
    $settings = [IO.File]::ReadAllText((Join-Path $Root ".env"))
    Assert-LocalSettingsComplete $settings
    & (Join-Path $PSScriptRoot "Initialize-ServiceDatabases.ps1")
    $connections = Get-LocalConnections $settings
    if ($connections.Game -and $connections.Directory) {
        Assert-LocalAccountsMoved (Read-DirectoryImportState (New-LocalServer $Root) $connections.Game $connections.Directory)
    }
}

# Writes a dump of a database to a folder on this computer, and returns its path once it is complete:
# pg_dump and the copy succeeded, both files have the same size, and pg_restore can read its contents.
function Save-LocalDatabaseDump([hashtable]$Server, [string]$Database, [string]$Folder, [string]$Name) {
    $null = New-Item -ItemType Directory -Force -Path $Folder
    $path = Join-Path $Folder $Name
    if (Test-Path -LiteralPath $path) { throw "The dump $path is already there." }
    $inside = "/tmp/$Name"
    $partial = "$path.partial"
    $run = {
        param([string]$Command, [string]$What)
        $result = Invoke-LocalDocker (@($Server.Exec) + @($Server.Container, "sh", "-c", $Command))
        if ($result.ExitCode -ne 0) { throw "$What failed with exit code $($result.ExitCode). $($result.Errors)" }
        $result.Lines
    }
    try {
        $null = & $run ('pg_dump -Fc -U $POSTGRES_USER -f ' + "$inside $Database") "pg_dump"
        $null = & $run "pg_restore --list $inside > /dev/null" "Reading the dump again"
        $size = [long]@(& $run "stat -c %s $inside" "Asking for the size of the dump")[0]
        $copy = Invoke-LocalDocker (@($Server.Copy) + @("$($Server.Container):$inside", $partial))
        if ($copy.ExitCode -ne 0) { throw "Copying the dump failed with exit code $($copy.ExitCode). $($copy.Errors)" }
        $copied = if (Test-Path -LiteralPath $partial) { (Get-Item -LiteralPath $partial).Length } else { 0 }
        if ($size -le 0 -or $copied -ne $size) { throw "The dump has $size bytes and its copy has $copied." }
        Move-Item -LiteralPath $partial -Destination $path
        $path
    }
    finally {
        $null = Invoke-LocalDocker (@($Server.Exec) + @($Server.Container, "rm", "-f", $inside))
        if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial }
    }
}

# Takes the accounts of a game from before over to the directory's database, when they are still in
# the game's. $Steps holds what it needs from the outside, each of which throws when it fails:
#   ReadState         the state that Get-DirectoryImportDecision takes
#   FindRunning       the names of what may still use the game
#   Dump              writes the dump and returns its path
#   MigrateGame       brings an older game to the last migration that the import takes, and returns
#                     the path of its log
#   MigrateDirectory  brings the directory's schema up to date
#   Import            DirectoryService's import command
function Invoke-DirectoryImport([hashtable]$Steps) {
    $state = & $Steps.ReadState
    $decision = Get-DirectoryImportDecision $state
    if ($decision -eq "none") {
        if ($state.HasCharacters -and -not $state.DirectoryHasAccounts) {
            Write-Warning "$($state.Game) has characters, and the directory's database has no account, so nobody can play them. If that database was lost, stop the stack and restore it from a backup. $($script:ImportHelp)"
        }
        return
    }
    if ($decision -eq "refuse") {
        throw "The accounts of $($state.Game) were taken in by another directory's database, and GameService would drop the old tables that are left. Nothing was changed. $($script:ImportHelp)"
    }

    Write-Step "The accounts are still in the game's database. They move to the directory's, once."
    $running = @(& $Steps.FindRunning)
    if ($running.Count -gt 0) {
        throw "The game must be stopped for that, and this still runs: $($running -join ', '). Nothing was changed. Run ./tools/LocalStack.ps1 Stop, and then Start again."
    }

    Write-Step "Writing a dump of the game's database first."
    $dump = "$(& $Steps.Dump)"
    if (-not $dump -or -not (Test-Path -LiteralPath $dump -PathType Leaf) -or (Get-Item -LiteralPath $dump).Length -eq 0) {
        throw "There is no dump of the game's database, so nothing was imported."
    }
    Write-Step "Dump: $dump. It holds account data, with e-mail addresses and password hashes, so keep it to yourself and delete it when the game has proven to work."
    try {
        if (-not $state.IsRecent) {
            Write-Step "Bringing the game's database to the version that the import takes."
            $log = & $Steps.MigrateGame
            if (-not (& $Steps.ReadState).IsRecent) { throw "The game's database did not reach $($script:LastSharedMigration). See $log." }
        }
        Write-Step "Preparing the directory's database."
        $null = & $Steps.MigrateDirectory
        Write-Step "Importing the accounts."
        $null = & $Steps.Import
        if ((Get-DirectoryImportDecision (& $Steps.ReadState)) -ne "none") { throw "The import ended, and the accounts are still in the game's database." }
    }
    catch {
        throw "$($_.Exception.Message) The start stops here, and another one goes on. The game from before is in the dump $dump. $($script:ImportHelp)"
    }
    Write-Step "The accounts are in the directory's database now."
}
