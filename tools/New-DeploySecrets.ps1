# Makes deploy/stack.env, the environment file of the production-like stack, with a random value for
# every secret that the Compose file requires, when the file does not exist. Git ignores the file,
# the Compose file has no default for any of them, and nothing here prints a secret. An existing
# file is kept, because the database passwords live inside the PostgreSQL volume once the stack ran,
# and only gets the secrets that it was made without. Those of a second Shard Group come with
# tools/Start-DeployStack.ps1 -ShardGroups 2.
#
# -Force replaces the file with new secrets, for a stack with one Shard Group. It refuses while the
# stack's PostgreSQL volume exists, because that volume would keep the old password: run
# tools/Stop-DeployStack.ps1 -RemoveVolumes first.
param(
    [switch]$Force
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "DeployStackCommon.ps1")

if ((Test-Path -LiteralPath $script:DeployEnvFile) -and -not $Force) {
    Add-DeployMissingSecrets
    Write-DeployStep "Existing secrets kept. Added any that a later version needs."
    exit 0
}

if ($Force -and (Test-DeployDocker)) {
    $volume = Get-DeployDockerLines @("volume", "inspect", $script:DeployPostgresVolume)
    if ($volume.ExitCode -eq 0) {
        Write-DeployStep "The PostgreSQL volume $($script:DeployPostgresVolume) exists and keeps its old password. Run tools/Stop-DeployStack.ps1 -RemoveVolumes first."
        exit 1
    }
}

New-DeployEnvFile
Write-DeployStep "Made deploy/stack.env with new random secrets."
exit 0
