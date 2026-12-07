# Renders the review sheet of an art asset: one row per exported root object, seen from four
# sides at the game camera pitch, plus a view with a 1.8 m mannequin for scale; a building's sheet
# leaves out its footprints and collider proxies, which the game never draws, an underground
# room's and an underground kit's their collider proxies and every face seen from behind, which the
# game culls, a kit's with every piece alone in its row. The sheet of an
# animation library shows every clip as frames on its preview bodies instead, with each tool held
# in the clip it is used with and each weapon in its hold and attack clips, the sheet of a
# garment template shows it on every body at rest and in the test poses, the sheet of a garment
# texture shows it on its template, the sheet of the garment cage shows it on every body with
# its distance from the skin and its standard lines, and the sheet of a paint layer shows it on
# every body with the underwear the body always wears, up close where it paints, and its canvas.
# The sheet of a garment template or a masked texture takes what it covers through the cache of
# the checks, as the syncs do. The last line says how long it took. The sheet is what a reviewer
# looks at before Approve-ArtAsset.ps1. See docs/ART_PIPELINE.md.
param(
    [Parameter(Mandatory = $true)]
    [string]$Asset,
    # Defaults to artifacts/art-previews/<Name>.png, which Git ignores.
    [string]$Output,
    # Computes what a garment template or a masked texture covers, without the cache of the checks.
    [switch]$NoCache,
    [string]$BlenderPath
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "ArtPipelineCommon.ps1")
$watch = [System.Diagnostics.Stopwatch]::StartNew()

$manifest = Read-ArtAssetManifest (Resolve-ArtAssetDirectory $Asset)
if ([string]::IsNullOrWhiteSpace($Output)) {
    $Output = Join-Path $script:ArtRepositoryRoot "artifacts/art-previews/$($manifest.Name).png"
}

$Output = [System.IO.Path]::GetFullPath($Output)
$blender = Resolve-ArtBlender $BlenderPath
if ($manifest.Kind -eq "garment") {
    # The sheet of a garment also shows what it covers, at rest and in the test poses; how it looks in
    # the clips is seen in the game views.
    $results = @(Invoke-ArtGarmentSheet $blender $manifest $Output -NoCache:$NoCache)
}
elseif ($manifest.Kind -eq "texture") {
    # The sheet of a texture is rendered in its template's file, with the texture on every version.
    # A texture with transparent parts also shows its own masks, at rest and in the test poses.
    $results = @(Invoke-ArtTextureSheet $blender $manifest $Output -NoCache:$NoCache)
}
else {
    $arguments = @("preview", "--output", $Output, "--kind", $manifest.Kind)
    if ($null -ne $manifest.Socket) {
        # The sheet of an attachment also shows it held on its socket by the bodies of the animation
        # library of its skeleton, in the first frame of Idle with the hand pose Grip when the library has
        # it, and with the arm in the attachment's hold clip when it names one.
        $library = Get-ArtHeldLibrary $manifest.Socket.Skeleton $manifest.HoldClip
        if ($null -eq $library) {
            throw "No animation library of the $($manifest.Socket.Skeleton) skeleton has the clips Idle and $($manifest.HoldClip) to show $($manifest.Name) held."
        }

        $arguments += @("--socket-bone", $manifest.Socket.Bone, "--held-library", "$($library.SourcePath)=$($library.Root)")
        if ($null -ne $manifest.HoldClip) {
            $arguments += @("--hold-clip", $manifest.HoldClip)
        }
    }
    elseif ($manifest.Building) {
        # The sheet of a building leaves out its footprints and collider proxies, as the game does.
        $arguments += @("--building")
    }
    elseif ($manifest.UndergroundRoom) {
        # The sheet of an underground room leaves out its collider proxies and draws no face from
        # behind, as the game does.
        $arguments += @("--underground-room")
    }
    elseif ($manifest.UndergroundKit) {
        # The sheet of an underground kit leaves out its collider proxies and every face seen from
        # behind, as the game does, and shows every piece alone in the light of an underground place.
        $arguments += @("--underground-kit")
    }
    elseif ($manifest.Kind -eq "animations") {
        # The sheet of an animation library shows each tool held in the rows of the clip it is used with,
        # and each weapon in the rows of its hold and attack clips.
        $arguments += Get-ArtHeldAttachmentArguments $manifest
    }
    elseif ($manifest.Kind -eq "cage") {
        $arguments += @("--roots", ($manifest.RootObjects -join ","), "--manifest", $manifest.ManifestPath)
    }
    elseif ($manifest.Kind -eq "paint") {
        # The sheet of a paint layer shows it with the underwear its bodies always wear, as the game does.
        $arguments += @("--paint", $manifest.Name, "--part", $manifest.Part, "--layer", $manifest.Layer,
            "--roots", (@($manifest.Bodies | ForEach-Object { $_.Root }) -join ","))
        $assets = @($manifest.Bodies | ForEach-Object { $_.Asset })
        foreach ($directory in @(Get-ArtAssetDirectories)) {
            $json = Get-Content -Raw -LiteralPath (Join-Path $directory "asset.json") | ConvertFrom-Json
            $other = Split-Path -Leaf $directory
            if ([string]$json.kind -eq "paint" -and [string]$json.category -eq "underwear" -and [string]$json.part -ceq $manifest.Part -and
                $other -cne $manifest.Name -and @($json.bodies | Where-Object { $assets -ccontains [string]$_ }).Count -gt 0) {
                $arguments += @("--other-paint", "$(Join-Path $directory "$other.blend")=${other}:$($json.layer)")
            }
        }
    }

    $results = @(Invoke-ArtBlender $blender $manifest $arguments)
}

Write-Host "Review sheet for $($manifest.Name): $Output"
Write-Host (Format-ArtElapsed $manifest.Name $watch $results)
