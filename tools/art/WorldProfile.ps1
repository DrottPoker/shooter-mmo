# Optional diagnostics for the World checkpoint. Use only in an Editor opened for this run.
function Invoke-ProfileCommand([string]$Name, [string[]]$Options = @()) {
    $reply = Invoke-EditorCommand $Name $Options
    # The shared CLI reader parses objects. A marker query returns a bare array, even for one match.
    if ($Name -eq "diagnostics profiler_markers" -and $reply.ExitCode -eq 0 -and $reply.Text.TrimStart().StartsWith("[")) {
        return ,(ConvertFrom-Json -InputObject ('{"markers":' + $reply.Text + '}')).markers
    }
    if ($reply.ExitCode -ne 0 -or -not $reply.Json -or $reply.Json.ok -eq $false) {
        throw "Unity could not run $Name. Check the Unity Console."
    }
    return $reply.Json
}

function Get-WorldRenderGraph {
    $existing = Invoke-EditorCode "find-viewer" 'return UnityEditor.EditorWindow.HasOpenInstances<UnityEditor.Rendering.RenderGraphViewer>();'
    $camera = Invoke-EditorCode "open-viewer" @'
var camera = UnityEngine.Camera.main;
if (camera == null || !UnityEditor.EditorApplication.ExecuteMenuItem("Window/Analysis/Render Graph Viewer")) return "";
return camera.name;
'@
    if (-not $camera) { throw "Could not open the Render Graph Viewer for the World camera." }
    $capture = $null
    try {
        $capture = Invoke-ProfileCommand "render_graph capture"
        $graphs = @(foreach ($graph in $capture.data.graphs) {
            foreach ($execution in $graph.executions) {
                if ($execution.executionName -cne $camera) { continue }
                $options = @("--graph", $graph.graphName, "--execution", "$($execution.executionId)")
                [pscustomobject]@{
                    name = $graph.graphName
                    metrics = (Invoke-ProfileCommand "render_graph metrics" $options).data
                    passes = (Invoke-ProfileCommand "render_graph passes" $options).data.passes
                }
            }
        })
        if ($graphs.Count -ne 1 -or -not $graphs[0].passes.Count) { throw "Expected one render graph with passes for $camera." }
        return $graphs[0]
    }
    finally {
        try {
            if ($capture) { $null = Invoke-ProfileCommand "render_graph resume" }
        }
        finally {
            # Unity persists viewer windows across Editor restarts.
            if ($existing -eq "False") {
                $null = Invoke-EditorCode "close-viewer" 'UnityEditor.EditorWindow.GetWindow<UnityEditor.Rendering.RenderGraphViewer>().Close(); return true;'
            }
        }
    }
}

function Save-WorldProfile([string]$Folder) {
    # Record before opening the Render Graph Viewer so its work stays out of the samples.
    $path = Join-Path $Folder "World.data"
    $record = Invoke-ProfileCommand "diagnostics profiler_record" @("--frames", "120", "--output-path", $path, "--areas", "CPU,Rendering,Memory")
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    do {
        Start-Sleep -Milliseconds 500
        $status = Invoke-ProfileCommand "diagnostics profiler_record_status"
    } while ($status.status -in "queued", "recording" -and [DateTime]::UtcNow -lt $deadline)

    if ($status.status -ne "completed" -or $status.captureId -ne $record.captureId -or
        -not $status.targetIsEditor -or $status.framesSaved -lt 120 -or -not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "The World recording did not save 120 Editor frames."
    }

    $session = Invoke-ProfileCommand "diagnostics profiler_session" @("--capture", $path, "--confirm")
    $options = @("--session", $session.sessionId)
    try {
        $summary = Invoke-ProfileCommand "diagnostics profiler_summary" $options
        $jobs = Invoke-ProfileCommand "diagnostics profiler_markers" ($options + @("--thread", "all", "--sort", "total", "--filter", "Job", "--limit", "50"))
        $main = Invoke-ProfileCommand "diagnostics profiler_markers" ($options + @("--filter", "Job", "--sort", "total"))
    }
    finally {
        $null = Invoke-ProfileCommand "diagnostics profiler_close" $options
    }

    $profile = [ordered]@{
        frames = $status.framesSaved
        summary = $summary
        jobs = $jobs
        mainThreadJobs = $main
        graph = Get-WorldRenderGraph
    }
    $profile | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath (Join-Path $Folder "World-profile.json") -Encoding UTF8
}
