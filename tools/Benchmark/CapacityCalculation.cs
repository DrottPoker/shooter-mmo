using System.Globalization;

namespace Mmorpg.Tools.Benchmark;

// What the calculation takes for granted and no run measured: tools/capacity/assumptions.json.
internal sealed record CapacityAssumptions(
    double VisitMinutes,
    double JoinsPerVisit,
    // The average number of players online, as a part of the highest.
    double AverageShareOfPeak,
    // A rush takes the number of players online from this part to all of them in RushMinutes.
    double RushStartShare,
    double RushMinutes,
    double SlowerServerFactor,
    double HighestUtilization,
    double HistoryDays,
    double ComputerProcessors,
    double ComputerMemoryGigabytes,
    double ComputerGigabits,
    double DatabaseMemoryGigabytes,
    int ProcessorsPerServiceProcess)
{
    internal double LoginsPerSecond(double players) => players / (VisitMinutes * 60);

    // The new players and the ones who replace those that leave meanwhile.
    internal double RushLoginsPerSecond(double players) =>
        (players * (1 - RushStartShare) / (RushMinutes * 60)) + (LoginsPerSecond(players) * (1 + RushStartShare) / 2);

    // How much the traffic of visits grows in a rush. What does not grow stays as at the full number.
    internal double RushFactor => Math.Max(1, RushLoginsPerSecond(1) / LoginsPerSecond(1));
}

internal sealed record CapacitySize(int Players, int PlayersPerShard = 1000, int PlayersPerGroup = 10000)
{
    internal int Shards => Divide(Players, PlayersPerShard);
    internal int Groups => Divide(Players, PlayersPerGroup);

    internal static int Divide(double amount, double size) => (int)Math.Ceiling(Math.Round(amount / size, 6));
}

// One kind of process or database. Processors is what all of them use together, Plan what to have for it.
internal sealed record CapacityNeed(
    string Name,
    int Units,
    CapacityEstimate Processors,
    double PlanProcessors,
    double Megabytes,
    int? Computers,
    string Note);

// How far a part that cannot simply get more processes is from its limit.
internal sealed record CapacityRoom(string Name, double Needed, double Reaches, string Unit, string Why)
{
    // Null while no run found the limit, so it is never ranked before one that is known.
    public bool LimitFound { get; init; } = true;
    internal double Times => Reaches / Needed;
}

internal sealed record CapacityAmount(string Name, CapacityEstimate Value, string Unit);

internal sealed record CapacityCorrection(string Name, double Factor, string Why);

internal sealed record CapacityAnswer(
    CapacitySize Size,
    IReadOnlyList<CapacityNeed> Needs,
    IReadOnlyList<CapacityAmount> Amounts,
    IReadOnlyList<CapacityRoom> Rooms,
    IReadOnlyList<CapacityCorrection> Corrections,
    IReadOnlyList<string> Missing);

// Turns the runs of the parts into what a number of players needs. docs/CAPACITY.md explains every step.
internal sealed class CapacityCalculation(IReadOnlyList<CapacityRun> all, CapacityAssumptions assumptions, double widening = 1)
{
    private const double Megabits = 1e6;
    private const double Gigabyte = 1e9;
    private readonly CapacityRun[] costs = [.. all.Where(run => run.Verdict == CapacityVerdict.Cost)];
    private readonly List<string> missing = [];

    internal CapacityAnswer Answer(CapacitySize size)
    {
        if (size.Players <= 0 || size.PlayersPerShard <= 0 || size.PlayersPerGroup % size.PlayersPerShard != 0)
        {
            throw new InvalidDataException("A Shard Group holds whole Shards.");
        }

        missing.Clear();
        var corrections = Corrections();
        var realGame = corrections[0].Factor;
        var deletes = corrections[1].Factor;
        List<CapacityNeed> needs = [];
        List<CapacityAmount> amounts = [];
        List<CapacityRoom> rooms = [];
        AddWorkers(size, needs, amounts, rooms);
        AddGroups(size, realGame * deletes, needs, amounts, rooms);
        AddDirectory(size, needs, amounts, rooms);
        AddSocial(size, needs, amounts, rooms);
        AddProxy(size, needs, amounts);
        return new(size, needs, amounts,
            [.. rooms.OrderBy(room => !room.LimitFound).ThenBy(room => room.Times)],
            corrections, [.. missing.Distinct()]);
    }

    // The two things that a synthetic group lacks. Neither is ever applied below 1.
    private CapacityCorrection[] Corrections()
    {
        // The game's own work: deaths, corpses, quests and vendors, which only the real Worlds make.
        List<double> ratios = [];
        foreach (var players in new[] { 500, 1000 })
        {
            foreach (var metric in new[] { CapacityMetric.WalBytes, CapacityMetric.Transactions })
            {
                if (At(CapacityPart.Worker, metric, players) is { Basis: CapacityBasis.Measured } real
                    && At(CapacityPart.Group, metric, players) is { } synthetic && synthetic.High > 0)
                {
                    ratios.Add(real.High / synthetic.High);
                }
            }
        }

        // Rows that leave after the history window cost about as much as those that arrive.
        var deleting = costs.Where(run => run.Part == CapacityPart.GroupWithDeletes).ToArray();
        var deletes = deleting
            .SelectMany(run => new[] { CapacityMetric.DatabaseProcessors, CapacityMetric.WalBytes, CapacityMetric.ServiceProcessors }
                .Select(metric => At(CapacityPart.Group, metric, run.Players) is { High: > 0 } without ? run.Values[metric] / without.High : 1))
            .ToArray();
        if (ratios.Count == 0)
        {
            missing.Add("No comparison of the synthetic group with the real game, so the group's cost has no correction for it.");
        }

        if (deletes.Length == 0)
        {
            missing.Add("No run in which old history was deleted, so the group's cost has none of it.");
        }

        return
        [
            new("The real game against the synthetic group", Math.Max(1, ratios.DefaultIfEmpty(1).Max()), "The largest ratio of WAL or transactions per player"),
            new("Deleting old history", Math.Max(1, deletes.DefaultIfEmpty(1).Max()), "The largest ratio of processor time or WAL with and without it")
        ];
    }

    private void AddWorkers(CapacitySize size, List<CapacityNeed> needs, List<CapacityAmount> amounts, List<CapacityRoom> rooms)
    {
        if (Need(CapacityPart.Worker, CapacityMetric.WorkerProcessors, size.PlayersPerShard) is not { } processors)
        {
            return;
        }

        var megabytes = At(CapacityPart.Worker, CapacityMetric.WorkerMegabytes, size.PlayersPerShard)!.High;
        needs.Add(CreateNeed("SimulationWorker, one per Shard", size.Shards, processors, megabytes, "One process per Shard"));
        var bits = At(CapacityPart.Worker, CapacityMetric.BitsOut, size.PlayersPerShard)!.Times(size.Shards);
        amounts.Add(new("Game traffic to players", bits.Scale(1 / Megabits), "Mbit/s"));
        amounts.Add(new("Game traffic from players", At(CapacityPart.Worker, CapacityMetric.BitsIn, size.PlayersPerShard)!.Times(size.Shards).Scale(1 / Megabits), "Mbit/s"));
        amounts.Add(new("Datagrams to players", At(CapacityPart.Worker, CapacityMetric.DatagramsOut, size.PlayersPerShard)!.Times(size.Shards), "a second"));
        if (Limit([CapacityPart.Worker]) is { } limit)
        {
            rooms.Add(new("Players in one Shard", size.PlayersPerShard, limit.Held, "players", limit.Why) { LimitFound = limit.Found });
        }
    }

    private void AddGroups(CapacitySize size, double correction, List<CapacityNeed> needs, List<CapacityAmount> amounts, List<CapacityRoom> rooms)
    {
        var players = size.PlayersPerGroup;
        if (Need(CapacityPart.Group, CapacityMetric.ServiceProcessors, players) is not { } service
            || Need(CapacityPart.Group, CapacityMetric.DatabaseProcessors, players) is not { } database)
        {
            return;
        }

        var joins = assumptions.RushLoginsPerSecond(players) * assumptions.JoinsPerVisit;
        var joining = Joins(CapacityMetric.JoinServiceSeconds, players).Scale(joins);
        var joiningDatabase = Joins(CapacityMetric.JoinDatabaseSeconds, players).Scale(joins);
        service = service.Scale(correction) + joining;
        database = database.Scale(correction) + joiningDatabase;
        needs.Add(CreateNeed("GameService, two processes per Shard Group", size.Groups, service,
            At(CapacityPart.Group, CapacityMetric.ServiceMegabytes, players)!.High * 2, "Both processes of a group together"));
        needs.Add(CreateDatabase("Game database, one per Shard Group", size.Groups, database));
        rooms.Add(DatabaseRoom("Game database of a group", database));
        if (Limit([CapacityPart.Group, CapacityPart.GroupWithDeletes]) is { } limit)
        {
            rooms.Add(new("Players in one Shard Group", players, limit.Held, "players", limit.Why) { LimitFound = limit.Found });
        }

        var wal = At(CapacityPart.Group, CapacityMetric.WalBytes, players)!.Scale(correction) + Joins(CapacityMetric.JoinWalBytes, players).Scale(joins);
        amounts.Add(new("Database log written, one group", wal.Scale(1 / Megabits), "MB/s"));
        amounts.Add(new("Database transactions, one group", At(CapacityPart.Group, CapacityMetric.Transactions, players)!.Scale(correction), "a second"));
        if (At(CapacityPart.Group, CapacityMetric.HistoryBytesPerPlayerHour, players) is not null)
        {
            // Per player hour, so it does not grow with the number of players and is never on a line.
            var hours = players * assumptions.AverageShareOfPeak * 24;
            amounts.Add(new("History kept, one group", PerPlayer(CapacityMetric.HistoryBytesPerPlayerHour, players).Scale(correction * hours * assumptions.HistoryDays / Gigabyte), "GB"));
            amounts.Add(new("Growth without an end, one group", PerPlayer(CapacityMetric.KeptBytesPerPlayerHour, players).Scale(correction * hours * 30 / Gigabyte), "GB a month"));
        }
    }

    private void AddDirectory(CapacitySize size, List<CapacityNeed> needs, List<CapacityAmount> amounts, List<CapacityRoom> rooms)
    {
        // A rush needs the visits of more players than are online.
        var visits = size.Players * assumptions.RushFactor;
        var runs = ForGroups(CapacityPart.DirectoryVisits, size.Groups);
        var service = Require(CapacityLine.At(runs, CapacityMetric.ServiceProcessors, visits), CapacityPart.DirectoryVisits);
        var logins = costs.Where(run => run.Part == CapacityPart.DirectoryLogins && run.Values.GetValueOrDefault(CapacityMetric.PerSecond) > 0).ToArray();
        if (service is null || logins.Length == 0)
        {
            missing.Add($"No usable run of {CapacityPart.DirectoryLogins}.");
            return;
        }

        CapacityEstimate PerLogin(string metric) => new(
            logins.Min(run => run.Values[metric] / run.Values[CapacityMetric.PerSecond]),
            logins.Max(run => run.Values[metric] / run.Values[CapacityMetric.PerSecond]),
            CapacityBasis.Multiplied);
        var rush = assumptions.RushLoginsPerSecond(size.Players);
        var hashing = PerLogin(CapacityMetric.ServiceProcessors).Scale(rush);
        var database = CapacityLine.At(runs, CapacityMetric.DatabaseProcessors, visits)! + PerLogin(CapacityMetric.DatabaseProcessors).Scale(rush);
        var redis = CapacityLine.At(runs, CapacityMetric.RedisProcessors, visits)! + PerLogin(CapacityMetric.RedisProcessors).Scale(rush);
        var megabytes = runs.Max(run => run.Values[CapacityMetric.ServiceMegabytes]);
        needs.Add(CreateService("DirectoryService", service + hashing, megabytes,
            string.Create(CultureInfo.InvariantCulture, $"{hashing.High:0.0} of its processors check passwords, {rush:0} a second")));
        needs.Add(CreateDatabase("Directory database", 1, database));
        needs.Add(CreateNeed("Redis", 1, redis, runs.Max(run => run.Values[CapacityMetric.RedisMegabytes]), "Runs on one processor"));
        rooms.Add(DatabaseRoom("Directory database", database));
        rooms.Add(new("Redis", Plan(redis) * assumptions.HighestUtilization, 1, "processors", "Redis works on one processor"));
        if (Limit([CapacityPart.DirectoryVisits], size.Groups) is { } limit)
        {
            rooms.Add(new("Visits of players in DirectoryService", visits, limit.Held, "players", limit.Why) { LimitFound = limit.Found });
        }

        amounts.Add(new("Directory database log written", CapacityLine.At(runs, CapacityMetric.WalBytes, visits)!.Scale(1 / Megabits), "MB/s"));
        var rows = costs.Concat(all).Where(run => run.Values.ContainsKey(CapacityMetric.SessionRowBytes) && run.Values.ContainsKey(CapacityMetric.PlayRowBytes)).ToArray();
        if (rows.Length > 0)
        {
            var visitsKept = assumptions.LoginsPerSecond(size.Players) * assumptions.AverageShareOfPeak * 86400 * assumptions.HistoryDays;
            double Bytes(CapacityRun run) => run.Values[CapacityMetric.SessionRowBytes] + (assumptions.JoinsPerVisit * run.Values[CapacityMetric.PlayRowBytes]);
            amounts.Add(new("History kept, directory", new(rows.Min(Bytes) * visitsKept / Gigabyte, rows.Max(Bytes) * visitsKept / Gigabyte, CapacityBasis.Multiplied), "GB"));
        }

        var returns = all.Where(run => run.Part == CapacityPart.DirectoryReturn && run.Verdict is not CapacityVerdict.Invalid
            && run.Values.GetValueOrDefault(CapacityMetric.PerSecond) > 0).ToArray();
        if (returns.Length > 0)
        {
            amounts.Add(new("Time until everybody is back after an outage", new(
                size.Players / returns.Max(run => run.Values[CapacityMetric.PerSecond]) / 60,
                size.Players / returns.Min(run => run.Values[CapacityMetric.PerSecond]) / 60,
                size.Players <= returns.Max(run => run.Players) ? CapacityBasis.Measured : CapacityBasis.Extrapolated), "minutes, with two processes"));
        }
    }

    private void AddSocial(CapacitySize size, List<CapacityNeed> needs, List<CapacityAmount> amounts, List<CapacityRoom> rooms)
    {
        var runs = costs.Where(run => run.Part == CapacityPart.Social).ToArray();
        var several = runs.Where(run => run.Instances == 2).ToArray();
        if (Require(CapacityLine.At(several, CapacityMetric.ServiceProcessors, size.Players), CapacityPart.Social) is not { } service)
        {
            return;
        }

        var database = CapacityLine.At(several, CapacityMetric.DatabaseProcessors, size.Players)!;
        // More processes put more friends on another one, which costs more. Two put half of them there.
        var processes = Processes(service);
        var spread = Spread(runs, CapacityMetric.ServiceProcessors, processes);
        for (var round = 0; round < 10 && Processes(service.Scale(spread)) is var next && next != processes; round++)
        {
            processes = next;
            spread = Spread(runs, CapacityMetric.ServiceProcessors, processes);
        }

        var megabytes = CapacityLine.At(several, CapacityMetric.ServiceMegabytes, size.Players)!;
        needs.Add(CreateService("SocialService", service.Scale(spread), megabytes.High / processes, "Holds a connection for every player"));
        database = database.Scale(Spread(runs, CapacityMetric.DatabaseProcessors, processes));
        needs.Add(CreateDatabase("Social database", 1, database));
        rooms.Add(DatabaseRoom("Social database", database));
        amounts.Add(new("Social database log written", CapacityLine.At(several, CapacityMetric.WalBytes, size.Players)!.Scale(1 / Megabits), "MB/s"));
        if (Limit([CapacityPart.Social]) is { } limit)
        {
            rooms.Add(new("Players in SocialService", size.Players, limit.Held, "players", limit.Why) { LimitFound = limit.Found });
        }
    }

    // The cost with this many processes, as a part of the cost with two.
    private static double Spread(CapacityRun[] runs, string metric, int processes)
    {
        var ratios = runs.Where(run => run.Instances == 1)
            .Select(one => (One: one.Values[metric], Two: runs.Where(run => run.Instances == 2 && run.Players == one.Players).Select(run => run.Values[metric]).DefaultIfEmpty(0).Max()))
            .Where(pair => pair.Two > pair.One)
            .Select(pair => pair.One / pair.Two)
            .ToArray();
        if (ratios.Length == 0 || processes <= 2)
        {
            return 1;
        }

        // A straight line through no friends (one process) and half of them (two) on another process.
        var one = ratios.Min();
        return one + ((1 - one) * 2 * (1 - (1d / processes)));
    }

    private void AddProxy(CapacitySize size, List<CapacityNeed> needs, List<CapacityAmount> amounts)
    {
        var requests = costs.Where(run => run.Part == CapacityPart.ProxyRequests && run.Values[CapacityMetric.Requests] > 0).ToArray();
        var directory = ForGroups(CapacityPart.DirectoryVisits, size.Groups);
        if (Need(CapacityPart.ProxySocial, CapacityMetric.ServiceProcessors, size.Players) is not { } sockets
            || Require(requests.Length > 0 ? CapacityEstimate.Zero : null, CapacityPart.ProxyRequests) is null
            || CapacityLine.At(directory, CapacityMetric.Requests, size.Players * assumptions.RushFactor) is not { } rate)
        {
            return;
        }

        // The busiest step, because a proxy with little to do spends most of its time waiting.
        var busiest = requests.MaxBy(run => run.Values[CapacityMetric.Requests])!;
        var perRequest = busiest.Values[CapacityMetric.ServiceProcessors] / busiest.Values[CapacityMetric.Requests];
        var processors = sockets + rate.Times(1).Scale(perRequest);
        var megabytes = At(CapacityPart.ProxySocial, CapacityMetric.ServiceMegabytes, size.Players)!;
        needs.Add(CreateService("Proxy (Caddy)", processors with { Basis = CapacityBasis.Extrapolated },
            megabytes.High / Processes(processors), "Every connection to a service with TLS"));
        // The container sends every byte twice: to the player and to the service.
        amounts.Add(new("Social traffic through the proxy", At(CapacityPart.ProxySocial, CapacityMetric.BytesSent, size.Players)!.Scale(8 / Megabits), "Mbit/s, both sides"));
    }

    // Widened by the worst miss of a prediction, unless a run had just this size.
    private double Plan(CapacityEstimate processors) =>
        processors.High * (processors.Basis >= CapacityBasis.Between ? widening : 1) * assumptions.SlowerServerFactor / assumptions.HighestUtilization;

    private int Processes(CapacityEstimate processors) =>
        CapacitySize.Divide(Plan(processors), assumptions.ProcessorsPerServiceProcess) + 1;

    // Several of the same that share computers, as many on each as fit.
    private CapacityNeed CreateNeed(string name, int units, CapacityEstimate each, double megabytesEach, string note)
    {
        var plan = Plan(each);
        var fits = (int)Math.Min(
            assumptions.ComputerProcessors / plan,
            assumptions.ComputerMemoryGigabytes * 1024 * assumptions.HighestUtilization / megabytesEach);
        return new(name, units, each.Times(units), plan * units, megabytesEach * units, fits > 0 ? CapacitySize.Divide(units, fits) : null, note);
    }

    // A shared service: as many processes as it needs, and one more so that one can stop.
    private CapacityNeed CreateService(string name, CapacityEstimate processors, double megabytesEach, string note)
    {
        var processes = Processes(processors);
        var perComputer = Math.Max(1, (int)(assumptions.ComputerProcessors / assumptions.ProcessorsPerServiceProcess));
        // Two computers at least, so that one can stop.
        return new(name, processes, processors, Plan(processors), megabytesEach * processes,
            Math.Max(2, CapacitySize.Divide(processes, perComputer)), note);
    }

    // A database lives on one computer and has a copy on another, which does the same writes.
    private CapacityNeed CreateDatabase(string name, int units, CapacityEstimate each)
    {
        var plan = Plan(each);
        var megabytes = assumptions.DatabaseMemoryGigabytes * 1024;
        var fits = plan > assumptions.ComputerProcessors
            ? 0
            : (int)Math.Min(assumptions.ComputerProcessors / plan, assumptions.ComputerMemoryGigabytes / assumptions.DatabaseMemoryGigabytes);
        int? computers = fits == 0 ? null : Math.Max(2, CapacitySize.Divide(units * 2, fits));
        return new(name, units, each.Times(units), plan * units, megabytes * units, computers,
            fits == 0 ? "Does not fit on one computer" : "Computers include a copy of every database; its memory is an assumption");
    }

    private CapacityRoom DatabaseRoom(string name, CapacityEstimate processors) => new(
        name, Plan(processors), assumptions.ComputerProcessors, "processors",
        "Calculated from its processor time: a database cannot be spread over computers");

    private CapacityEstimate Joins(string metric, int players)
    {
        var runs = costs.Where(run => run.Part == CapacityPart.Group && run.Players <= players * 1.05 && run.Values.ContainsKey(metric)).ToArray();
        return runs.Length == 0 ? CapacityEstimate.Zero : new(runs.Min(run => run.Values[metric]), runs.Max(run => run.Values[metric]), CapacityBasis.Multiplied);
    }

    // For values that are per player already: the runs of the largest size up to this one.
    private CapacityEstimate PerPlayer(string metric, int players)
    {
        var runs = costs.Where(run => run.Part == CapacityPart.Group && run.Values.ContainsKey(metric)).ToArray();
        var largest = runs.Where(run => run.Players <= players * 1.05).Select(run => run.Players).DefaultIfEmpty(runs.Min(run => run.Players)).Max();
        var same = runs.Where(run => run.Players == largest).Select(run => run.Values[metric]).ToArray();
        return new(same.Min(), same.Max(), CapacityBasis.Multiplied);
    }

    // The largest size of a part that held, and the smallest one above it that did not.
    private (int Held, bool Found, string Why)? Limit(string[] parts, int? groups = null)
    {
        var runs = all.Where(run => parts.Contains(run.Part) && run.Verdict != CapacityVerdict.Invalid).ToArray();
        if (groups is { } count)
        {
            runs = [.. runs.Where(run => run.Groups == NearestGroups(runs, count))];
        }

        var failed = runs.Where(run => run.Verdict == CapacityVerdict.Failed).ToArray();
        var held = runs.Where(run => run.Verdict != CapacityVerdict.Failed
            && failed.All(other => other.Players > run.Players)).Select(run => run.Players).DefaultIfEmpty(0).Max();
        if (held == 0)
        {
            return null;
        }

        var first = failed.OrderBy(run => run.Players).FirstOrDefault();
        if (first is null)
        {
            return (held, false, "No run reached the limit");
        }

        // A full computer is the limit of this computer and not of the part.
        var full = first.BusyPercent > CapacityRules.FullComputerPercent;
        return (held, !full, string.Create(CultureInfo.InvariantCulture,
            $"{first.Players:N0} failed: {string.Join(" ", first.Reasons)}{(full ? " This whole computer was full." : string.Empty)}"));
    }

    private CapacityRun[] ForGroups(string part, int groups)
    {
        var runs = costs.Where(run => run.Part == part).ToArray();
        return runs.Length == 0 ? runs : [.. runs.Where(run => run.Groups == NearestGroups(runs, groups))];
    }

    private static int NearestGroups(CapacityRun[] runs, int groups) =>
        runs.Select(run => run.Groups).Distinct().MinBy(count => Math.Abs(Math.Log((double)count / groups)));

    private CapacityEstimate? At(string part, string metric, int players) =>
        CapacityLine.At(costs.Where(run => run.Part == part), metric, players);

    private CapacityEstimate? Need(string part, string metric, int players) => Require(At(part, metric, players), part);

    private CapacityEstimate? Require(CapacityEstimate? estimate, string part)
    {
        if (estimate is null)
        {
            missing.Add($"No usable run of {part}.");
        }

        return estimate;
    }
}
