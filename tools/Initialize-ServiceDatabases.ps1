# Provisions the local databases of DirectoryService and SocialService and adds the settings that .env
# lacks, without changing one that is there. A connection string of your own is left alone, and so is
# its database. With -ShardGroups 2 also the database and the secret of the second Shard Group.
param([ValidateRange(1, 2)][int]$ShardGroups = 1)

$ErrorActionPreference = "Stop"
$StackStepPrefix = "local"
. (Join-Path $PSScriptRoot "LocalStackCommon.ps1")
. (Join-Path $PSScriptRoot "DeployStackCommon.ps1")
. (Join-Path $PSScriptRoot "LocalDatabase.ps1")
$root = Split-Path $PSScriptRoot -Parent
$file = Join-Path $root ".env"
if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Configure the local .env file first." }
$settings = [IO.File]::ReadAllText($file)
$lines = @(Get-MissingLocalSettings $settings $ShardGroups)
if ($lines.Count -gt 0) {
    [IO.File]::AppendAllText($file, "`n" + ($lines -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
    $settings = [IO.File]::ReadAllText($file)
    Write-Host "Added to .env: $(($lines | ForEach-Object { ($_ -split '=', 2)[0] }) -join ', ')."
}

$server = New-LocalServer $root
foreach ($database in Get-ProvisionedDatabases $ShardGroups) {
    $password = Get-ProvisionedPassword (Get-LocalSetting $settings "ConnectionStrings__$($database.Setting)") $database.Name
    if (-not $password) {
        Write-Host "Custom connection ConnectionStrings__$($database.Setting) found. Skipping its database."
        continue
    }
    try {
        Invoke-WithEnvironment @{ $database.Password = $password } {
            $null = Invoke-LocalSql $server "" ([IO.File]::ReadAllText((Join-Path $root $database.Script))) @($database.Password)
        }
    }
    catch { throw "Start the development PostgreSQL container and retry. $($_.Exception.Message)" }
    if (-not (Test-LocalLogin $server $database.Name $password)) {
        throw "PostgreSQL has $($database.Name) already, with another password than ConnectionStrings__$($database.Setting) in .env. Nothing changes the password of an existing login: put the earlier line back into .env, for example from a copy of the file."
    }
    Write-Host "Local database $($database.Name) provisioned."
}
