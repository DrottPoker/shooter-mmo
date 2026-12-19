$ErrorActionPreference = "Stop"
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$unityRoot = Join-Path $repositoryRoot "src/Client"
$manifestPath = Join-Path $unityRoot "Packages\manifest.json"
$unityLockPath = Join-Path $unityRoot "Packages\packages-lock.json"
$exactVersionPattern = '^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$'

# The LiteNetLib <version>-upm tag points at this commit. Review both values together on upgrade.
$liteNetLibVersion = "2.1.4"
$liteNetLibRevision = "3bfa89948f6fa4e00c421f75cbd999e048f493d8"
$liteNetLibSource = "https://github.com/RevenantX/LiteNetLib.git?path=/LiteNetLib#$liteNetLibRevision"

$manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
if ($manifest.dependencies.'com.revenantx.litenetlib' -cne $liteNetLibSource) {
    throw "Unity LiteNetLib must use the reviewed Git revision for $liteNetLibVersion."
}
foreach ($dependency in $manifest.dependencies.PSObject.Properties) {
    if ($dependency.Name -eq "com.revenantx.litenetlib") {
        continue
    }

    $version = [string]$dependency.Value
    if ($version.StartsWith("file:")) {
        $localPath = Join-Path (Split-Path $manifestPath) $version.Substring(5)
        if (-not (Test-Path -LiteralPath $localPath)) {
            throw "Unity local package '$($dependency.Name)' points to missing path '$version'."
        }

        continue
    }

    if ($version -notmatch $exactVersionPattern) {
        throw "Unity dependency '$($dependency.Name)' must use an exact version, actual value: '$version'."
    }
}

if (-not (Test-Path -LiteralPath $unityLockPath)) {
    throw "Unity Packages/packages-lock.json is required."
}

$unityLock = Get-Content -Raw -LiteralPath $unityLockPath | ConvertFrom-Json
$lockedLiteNetLib = $unityLock.dependencies.'com.revenantx.litenetlib'
if ($lockedLiteNetLib.source -cne 'git' -or $lockedLiteNetLib.version -cne $liteNetLibSource -or
    $lockedLiteNetLib.hash -cne $liteNetLibRevision) {
    throw "Unity LiteNetLib lock must match the reviewed Git source and commit."
}

$lockedDependencyNames = $unityLock.dependencies.PSObject.Properties.Name
foreach ($dependency in $manifest.dependencies.PSObject.Properties) {
    if ($dependency.Name -notin $lockedDependencyNames) {
        throw "Unity lock file is missing direct dependency '$($dependency.Name)'."
    }
}

$liteNetLibVersions = @{}
$xunitV3Versions = @{}
# Keep ignored and untracked inputs. Never walk other checkouts or follow directory links.
function Get-DependencyFiles([string]$Root) {
    $directories = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $directories.Push([IO.DirectoryInfo]::new($Root))
    while ($directories.Count) {
        $directory = $directories.Pop()
        foreach ($entry in $directory.EnumerateFileSystemInfos()) {
            if ($entry -is [IO.FileInfo]) {
                if ($entry.Extension -in '.csproj', '.props', '.targets') { $entry }
            }
            elseif ($entry.Name -notin 'bin', 'obj', '.git' -and
                -not ($directory.FullName -eq $Root -and $entry.Name -eq '.claude') -and
                -not ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                $directories.Push($entry)
            }
        }
    }
}

foreach ($projectFile in (Get-DependencyFiles $repositoryRoot)) {
    $projectPath = $projectFile.FullName.Substring($repositoryRoot.Length + 1).Replace('\', '/')
    [xml]$project = Get-Content -Raw -LiteralPath $projectFile.FullName
    foreach ($packageReference in $project.Project.ItemGroup.PackageReference) {
        if ($null -eq $packageReference) {
            continue
        }

        $version = [string]$packageReference.Version
        if ([string]::IsNullOrWhiteSpace($version)) {
            $version = [string]$packageReference.Version.'#text'
        }

        if ($version -notmatch $exactVersionPattern) {
            throw "NuGet dependency '$($packageReference.Include)' in '$projectPath' must use an exact version."
        }

        if ($packageReference.Include -eq "LiteNetLib") {
            $liteNetLibVersions[$projectPath] = $version
        }

        if ($packageReference.Include -like "xunit.v3*") {
            $xunitV3Versions["$projectPath $($packageReference.Include)"] = $version
        }
    }
}

# The xunit.v3 packages ship together, so test projects and test libraries must use one version.
$distinctXunitV3Versions = @($xunitV3Versions.Values | Sort-Object -Unique)
if ($distinctXunitV3Versions.Count -gt 1) {
    $details = ($xunitV3Versions.GetEnumerator() | Sort-Object Name |
        ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ", "
    throw "xunit.v3 package versions must match across the test projects: $details."
}

# The server, bot tools, and Unity client must speak the same LiteNetLib wire protocol.
$liteNetLibVersions["Packages/manifest.json"] = $liteNetLibVersion
$distinctLiteNetLibVersions = @($liteNetLibVersions.Values | Sort-Object -Unique)
if ($distinctLiteNetLibVersions.Count -ne 1) {
    $details = ($liteNetLibVersions.GetEnumerator() | Sort-Object Name |
        ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ", "
    throw "LiteNetLib versions must match across the server, tools, and Unity client: $details."
}

$trackedBuilds = & git -C $repositoryRoot ls-files "src/Client/ClientBuilds" "src/Client/Builds"
if ($LASTEXITCODE -ne 0) {
    throw "Could not inspect tracked Unity build output."
}

if ($trackedBuilds) {
    throw "Generated Unity client builds must not be tracked by Git."
}

Write-Output "Dependency policy verification passed."
