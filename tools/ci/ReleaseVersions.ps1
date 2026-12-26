# Only a clean source snapshot can serve as an automatic comparison base.
function Get-CleanReleaseCommit([string]$Root) {
    $commit = git -C $Root rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0 -or $commit -cnotmatch '^[0-9a-f]{40}$') { return 'unknown' }
    $changes = git -C $Root status --porcelain --untracked-files=normal
    if ($LASTEXITCODE -ne 0 -or $changes) { return 'unknown' }
    $commit
}

function Get-LocalReleaseVersion($Service, $Process, $Record) {
    if (!$Process) { return 'unknown' }
    $dll = Get-Item -LiteralPath ([IO.Path]::ChangeExtension($Service.Exe, 'dll')) -ErrorAction SilentlyContinue
    if (!$dll -or $dll.LastWriteTimeUtc -gt $Process.StartTime.ToUniversalTime()) { return 'unknown' }
    if ($dll.VersionInfo.ProductVersion -cnotmatch '\+([a-f0-9]{40})$') { return 'unknown' }
    $commit = $Matches[1]
    if ($Record.Revision -ceq $commit) { return $commit }
    # Older process records and dirty builds only identify the source checkout.
    "unverified-$commit"
}

# Read the image backing the running container. A newer tag may already exist.
function Get-DeployVersions([string]$Project) {
    $names = [ordered]@{
        'directory-service' = 'DirectoryService'; 'directory-service-2' = 'DirectoryService'
        'game-service' = 'GameService'; 'game-service-2' = 'GameService'
        'social-service' = 'SocialService'; 'social-service-2' = 'SocialService'; 'simulation-worker' = 'SimulationWorker'
        'game-service-group-2' = 'GameService'; 'simulation-worker-group-2' = 'SimulationWorker'
    }
    foreach ($service in $names.Keys) {
        $version = 'unknown'
        $containers = Invoke-NativeCommand docker @('ps', '--quiet', '--no-trunc',
            '--filter', "label=com.docker.compose.project=$Project", '--filter', "label=com.docker.compose.service=$service")
        if ($containers.ExitCode -eq 0 -and !$containers.Output.Count) {
            # A stack has a second Shard Group and a second SocialService only when it was asked for them.
            if ($service -cmatch '-group-\d+$|^social-service-2$') { continue }
            $version = 'offline'
        }
        if ($containers.ExitCode -eq 0 -and $containers.Output.Count -eq 1) {
            $container = Invoke-NativeCommand docker @('container', 'inspect', '--format', '{{.State.Running}} {{.Image}}', $containers.Output[0])
            if ($container.ExitCode -eq 0 -and $container.Output[0] -cmatch '^true (sha256:[a-f0-9]{64})$') {
                $image = Invoke-NativeCommand docker @('image', 'inspect', '--format', '{{json .Config.Labels}}', $Matches[1])
                if ($image.ExitCode -eq 0) {
                    $revision = ($image.Output[0] | ConvertFrom-Json).'org.opencontainers.image.revision'
                    if ($revision -cmatch '^[a-f0-9]{40}$') { $version = $revision }
                }
            }
        }
        $name = $names[$service] + $(if ($service -cmatch '((-group)?-\d+)$') { $Matches[1] })
        [pscustomobject]@{ Name = $name; Component = $names[$service]; Version = $version }
    }
}

function Get-PublishedVersion([string]$Folder, [string]$Environment) {
    $manifest = Join-Path $Folder 'current.json'
    if (!(Test-Path -LiteralPath $manifest)) { return 'unpublished' }
    try {
        $entry = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
        if ($entry -is [array] -or $entry.environment -isnot [string] -or $entry.environment -cne $Environment -or
            $entry.commit -isnot [string] -or $entry.commit -cnotmatch '^[0-9a-f]{40}$' -or
            $entry.sha256 -isnot [string] -or $entry.sha256 -cnotmatch '^[0-9A-F]{64}$') { return 'invalid' }
        $name = "MMORPG-$($entry.commit)-$($entry.sha256).zip"
        if ($entry.file -isnot [string] -or $entry.file -cne $name) { return 'invalid' }
        $file = Join-Path $Folder $name
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256 -ErrorAction Stop).Hash -cne $entry.sha256) {
            return 'invalid'
        }
        $entry.commit
    }
    catch { 'invalid' }
}

function Publish-ClientPackage([string]$Source, [string]$Folder, [string]$Environment,
    [string]$Commit, [string]$ExcludePattern) {
    if ($Commit -cnotmatch '^[0-9a-f]{40}$' -or !(Test-Path -LiteralPath (Join-Path $Source 'MMORPG.exe') -PathType Leaf)) {
        throw 'Expected a player built from a clean commit.'
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $null = [IO.Directory]::CreateDirectory($Folder)
    $id = [guid]::NewGuid().ToString('N')
    $zip = Join-Path $Folder "$id.zip.tmp"
    $temp = Join-Path $Folder "$id.json.tmp"
    $current = Join-Path $Folder 'current.json'
    try {
        $archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
        try {
            foreach ($file in Get-ChildItem -LiteralPath $Source -File -Recurse) {
                $relative = $file.FullName.Substring($Source.Length + 1).Replace('\', '/')
                if (($relative -split '/')[0] -match $ExcludePattern) { continue }
                $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $relative)
            }
        }
        finally { $archive.Dispose() }
        $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
        $package = Join-Path $Folder "MMORPG-$Commit-$hash.zip"
        if (!(Test-Path -LiteralPath $package)) { [IO.File]::Move($zip, $package) }
        elseif ((Get-FileHash -LiteralPath $package).Hash -cne $hash) { throw 'Existing package is corrupt.' }
        # Switch the pointer only after the immutable archive is complete.
        $entry = @{ environment = $Environment; commit = $Commit; sha256 = $hash
            file = [IO.Path]::GetFileName($package); publishedUtc = [datetime]::UtcNow.ToString('o') }
        [IO.File]::WriteAllText($temp, ($entry | ConvertTo-Json))
        if ([IO.File]::Exists($current)) { [IO.File]::Replace($temp, $current, [NullString]::Value) }
        else { [IO.File]::Move($temp, $current) }
        $package
    }
    finally {
        [IO.File]::Delete($zip)
        [IO.File]::Delete($temp)
    }
}
