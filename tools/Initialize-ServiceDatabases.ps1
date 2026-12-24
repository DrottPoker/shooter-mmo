# Provisions the local databases of DirectoryService and SocialService and adds the settings that .env
# lacks, without changing one that is there. A connection string of your own is left alone, and so is
# its database.
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "DeployStackCommon.ps1")
. (Join-Path $PSScriptRoot "LocalDatabase.ps1")
$root = Split-Path $PSScriptRoot -Parent
$file = Join-Path $root ".env"
if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Configure the local .env file first." }
$settings = [IO.File]::ReadAllText($file)
$lines = @(Get-MissingLocalSettings $settings)
if ($lines.Count -gt 0) {
    [IO.File]::AppendAllText($file, "`n" + ($lines -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
    $settings = [IO.File]::ReadAllText($file)
    Write-Host "Added to .env: $(($lines | ForEach-Object { ($_ -split '=', 2)[0] }) -join ', ')."
}

$server = New-LocalServer $root
foreach ($database in $ProvisionedDatabases) {
    $password = Get-ProvisionedPassword (Get-LocalSetting $settings "ConnectionStrings__$($database.Setting)") $database.Name
    if (-not $password) {
        Write-Host "Custom connection ConnectionStrings__$($database.Setting) found. Skipping its database."
        continue
    }
    $previous = [Environment]::GetEnvironmentVariable($database.Password)
    try {
        [Environment]::SetEnvironmentVariable($database.Password, $password)
        $null = Invoke-LocalSql $server "" ([IO.File]::ReadAllText((Join-Path $root $database.Script))) @($database.Password)
    }
    catch { throw "Start the development PostgreSQL container and retry. $($_.Exception.Message)" }
    finally { [Environment]::SetEnvironmentVariable($database.Password, $previous) }
    Write-Host "Local database $($database.Name) provisioned."
}
