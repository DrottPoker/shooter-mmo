# Provision the local SocialService without changing an existing password.
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "DeployStackCommon.ps1")
$root = Split-Path $PSScriptRoot -Parent
$file = Join-Path $root ".env"
if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Configure the local .env file first." }
$settings = [IO.File]::ReadAllText($file)
$lines = @()
if ($settings -notmatch '(?im)^\s*Social__ServiceKey\s*=') {
    $lines += "Social__ServiceKey=$(New-DeployRandomSecret)"
}
if ($settings -match '(?im)^\s*ConnectionStrings__Social\s*=(.+)$') {
    $connection = $Matches[1].Trim()
    if ($connection -notmatch '(?i)Database=shooter_social;' -or $connection -notmatch '(?i)Username=shooter_social;' -or
        $connection -notmatch '(?i);Password=([a-f0-9]{32,})$') {
        throw "The existing Social connection is customized. Provision that database and login separately."
    }
    $password = $Matches[1]
}
else {
    $password = New-DeployRandomSecret
    $lines += "ConnectionStrings__Social=Host=127.0.0.1;Port=5432;Database=shooter_social;Username=shooter_social;Password=$password"
}
if ($lines.Count -gt 0) {
    [IO.File]::AppendAllText($file, "`n" + ($lines -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
}
$previous = $env:SOCIAL_DB_PASSWORD
try {
    $env:SOCIAL_DB_PASSWORD = $password
    Get-Content -LiteralPath (Join-Path $root "deploy/provision-social.sql") |
        docker compose -f (Join-Path $root "docker-compose.yml") exec -T -e SOCIAL_DB_PASSWORD postgres sh -c 'psql -X -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
    if ($LASTEXITCODE -ne 0) { throw "Start the development PostgreSQL container and retry." }
}
finally {
    $env:SOCIAL_DB_PASSWORD = $previous
}
Write-Host "Local social database provisioned. Restart GameService and start SocialService."
