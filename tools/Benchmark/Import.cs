using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mmorpg.Tools.Benchmark;

// Historical tools have different contracts. Only project named measurements, never logs or settings.
internal static class Import
{
    internal static Report Read(string path)
    {
        if (Directory.Exists(path))
        {
            string summary = Path.Combine(path, "summary.json");
            path = File.Exists(summary) ? summary : Path.Combine(path, "result.json");
        }
        string parent = Path.GetDirectoryName(Path.GetFullPath(path))!;
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        string kind;
        string selection;
        Dictionary<string, decimal> values = [];
        SortedDictionary<string, string> profile = new(StringComparer.Ordinal);
        List<string> warnings = ["Partial evidence: original run has no resolved suite. Raw comparison only."];
        string? commit = Text(root, "commit");
        bool? dirty = Boolean(root, "treeDirty");
        string? timestamp = Text(root, "date") ?? Text(root, "recordingStartUtc");

        if (root.TryGetProperty("keyNumbers", out var numbers) && Text(root, "scenario") is string scenario)
        {
            kind = "load";
            selection = Files.Id(scenario);
            Profile(root, "mode", "workload", "bots", "steadySeconds");
            profile["network"] = LoadEvidence.Network(root);
            if (root.TryGetProperty("network", out var network) && network.ValueKind == JsonValueKind.Object)
            {
                Profile(network, "roundTripMs", "roundTripJitterMs");
                if (network.TryGetProperty("seed", out var seed) && seed.ValueKind == JsonValueKind.Number)
                {
                    profile["networkSeed"] = seed.GetRawText();
                }
            }
            ReadMachine();
            Numbers(numbers, "", "workerTickP99Ms", "inputAckP99Ms", "remoteUpdateRateP5Hz", "bytesOutPerBotPerSecond",
                "generatorPollLatenessP99Ms", "workerLoopBusyAveragePercent");
            if (root.TryGetProperty("verdict", out var rules))
            {
                foreach (var rule in rules.EnumerateArray())
                {
                    if (Text(rule, "rule") is string name && Regex.IsMatch(name, "^[a-z0-9_]+$"))
                    {
                        Numbers(rule, name + ".", "measured", "limit");
                        if (Boolean(rule, "passed") == false)
                        {
                            warnings.Add($"Failed rule: {name}.");
                        }
                    }
                }
            }
            if (root.TryGetProperty("burst", out var burst) && burst.ValueKind == JsonValueKind.Object)
            {
                Profile(burst, "kind", "accounts", "deadlineSeconds");
                Numbers(burst, "burst.", "completed", "completedInTime", "incomplete", "refusals",
                    "retries", "medianSeconds", "longestSeconds");
            }
            string report = Path.Combine(parent, "generator-report.json");
            if (Path.GetFileName(path) == "summary.json" && File.Exists(report))
            {
                using var generator = JsonDocument.Parse(File.ReadAllText(report));
                var source = generator.RootElement;
                var config = source.GetProperty("configuration");
                if (config.GetProperty("botCount").GetInt32() != root.GetProperty("bots").GetInt32() ||
                    config.GetProperty("steadyDurationSeconds").GetDouble() != root.GetProperty("steadySeconds").GetDouble() ||
                    Text(config, "workload") != Text(root, "workload"))
                {
                    throw new InvalidDataException("Mismatched generator report.");
                }
                Profile(config, "seed", "rampStep", "rampIntervalSeconds", "worldId", "shardId", "botStartIndex",
                    "sessionValidationRequestsPerBot", "inventoryOperationIntervalSeconds", "lootOperationIntervalSeconds");
                Numbers(source.GetProperty("bots"), "bots.", "joinedBots", "completedBots", "failedBots");
                if (source.TryGetProperty("playing", out var playing) && playing.ValueKind == JsonValueKind.Object &&
                    playing.TryGetProperty("steadyCounters", out var counters))
                {
                    Numbers(counters, "playing.", "walkerRepositions", "gatherYields", "vendorSales", "kills");
                }
            }
        }
        else if (root.TryGetProperty("layouts", out var layouts))
        {
            kind = "replication";
            selection = "layouts";
            ReadMachine();
            foreach (var layout in layouts.EnumerateArray())
            {
                string name = Files.Id(layout.GetProperty("name").GetString()!);
                foreach (var field in new[] { "players", "mobs", "movingPlayers", "movingMobs", "warmUpTicks", "measuredTicks" })
                {
                    profile[name + "." + field] = layout.GetProperty(field).GetInt32().ToString(CultureInfo.InvariantCulture);
                }
                Numbers(layout.GetProperty("deterministic"), name + ".", "snapshotBytes", "droppedSnapshotPackets",
                    "allBytesPerPlayerPerSecond", "updateRateP5Hz", "deferredShare", "packetsPerSecond");
                Numbers(layout.GetProperty("timing"), name + ".", "tickAverageMs", "tickP99Ms",
                    "interestP99Ms", "broadcastP99Ms", "allocatedBytesPerTick");
            }
        }
        else if (root.TryGetProperty("phases", out var phases) && root.TryGetProperty("players", out _))
        {
            kind = "social";
            selection = "websocket";
            Profile(root, "players", "friends", "runtime", "processorCount");
            foreach (var phase in phases.EnumerateArray())
            {
                Numbers(phase, Files.Id(phase.GetProperty("name").GetString()!) + ".",
                    "samples", "seconds", "perSecond", "p50Ms", "p95Ms", "p99Ms", "allocatedBytesPerSample");
            }
        }
        else if (root.TryGetProperty("expectedBots", out _) && root.TryGetProperty("summary", out var crowd))
        {
            kind = "crowd";
            selection = Files.Id(Text(root, "mode") ?? "crowd");
            Profile(root, "expectedBots", "expectedMobs", "mobActorId", "standing", "runtime", "platform",
                "developmentBuild", "screenWidth", "screenHeight", "graphicsDevice", "graphicsApi", "processor",
                "processorCount", "systemMemoryMegabytes", "qualityLevel", "vSyncCount", "targetFrameRate");
            if (!profile.ContainsKey("graphicsApi"))
            {
                warnings.Add("Graphics API not recorded.");
            }
            Numbers(root, "", "fewestShownBots", "fewestShownMobs", "ownerSnapshotsPerSecond", "crowdShownSeconds",
                "allocatedMegabytes", "reservedMegabytes", "managedHeapMegabytes", "spawnsPerSecond", "despawnsPerSecond");
            if (crowd.ValueKind == JsonValueKind.Object)
            {
                Frames(crowd, "");
            }
            foreach (string key in new[] { "arrival", "returnArrival" })
            {
                if (root.TryGetProperty(key, out var stretch) && Boolean(stretch, "measured") == true)
                {
                    Numbers(stretch, key + ".", "shownSeconds");
                    Frames(stretch.GetProperty("summary"), key + ".");
                }
            }
            string build = Path.Combine(parent, "build.json");
            if (File.Exists(build))
            {
                using var stamp = JsonDocument.Parse(File.ReadAllText(build));
                commit = Text(stamp.RootElement, "commit");
                dirty = Boolean(stamp.RootElement, "dirty");
            }
        }
        else
        {
            throw new InvalidDataException("Expected a load summary, replication, social or crowd report.");
        }

        if (values.Count == 0)
        {
            throw new InvalidDataException("No recognized measurements.");
        }
        if (commit == null || !Regex.IsMatch(commit, @"\A[0-9a-f]{7,64}\z"))
        {
            commit = null;
            warnings.Add("Unknown commit.");
        }
        if (dirty != false)
        {
            warnings.Add("Source state dirty or unknown.");
        }
        var date = DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.UtcDateTime : File.GetLastWriteTimeUtc(path);
        string fingerprint = Files.Fingerprint(profile);
        string id = Files.Fingerprint(new { kind, selection, commit, dirty, fingerprint, date, values, warnings })[..32];
        return new Report(1, id, date, kind, selection, commit, dirty, fingerprint, [.. warnings], values, [], null)
        { Metadata = profile };

        void ReadMachine()
        {
            if (root.TryGetProperty("machine", out var machine))
            {
                Profile(machine, "cpu", "logicalCores", "memoryBytes", "operatingSystem", "dotNet");
            }
        }

        void Profile(JsonElement element, params string[] keys)
        {
            foreach (string key in keys)
            {
                if (element.TryGetProperty(key, out var item) && item.ValueKind is
                    JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                {
                    profile[key] = item.ToString();
                }
            }
        }

        void Numbers(JsonElement element, string prefix, params string[] keys)
        {
            foreach (string key in keys)
            {
                if (element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number)
                {
                    values.Add(prefix + key, value.GetDecimal());
                }
            }
        }

        void Frames(JsonElement element, string prefix)
        {
            Numbers(element, prefix, "slowFrames", "hitchFrames", "remoteStarvedPercent", "durationSeconds");
            if (element.TryGetProperty("frameMilliseconds", out var frames))
            {
                Numbers(frames, prefix + "frameMs.", "p50", "p95", "p99", "maximum");
            }
        }
    }

    private static string? Text(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool? Boolean(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) &&
        value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
}
