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
    // How long the stored results of item operations stay.
    double ItemResultDays,
    double ComputerProcessors,
    double ComputerMemoryGigabytes,
    double ComputerGigabits,
    double DatabaseMemoryGigabytes,
    int ProcessorsPerServiceProcess,
    int FriendsPerPlayer,
    // How much too low the worst prediction ever was. The comparisons only know the predictions for the
    // code of the saved runs, so a new measurement would otherwise forget it.
    double WorstKnownMiss)
{
    internal double LoginsPerSecond(double players) => players / (VisitMinutes * 60);

    // The new players and the ones who replace those that leave, at the end, when everybody is online.
    internal double RushLoginsPerSecond(double players) =>
        (players * (1 - RushStartShare) / (RushMinutes * 60)) + LoginsPerSecond(players);

    // How much the traffic of visits grows in a rush. What does not grow stays as at the full number.
    internal double RushFactor => RushLoginsPerSecond(1) / LoginsPerSecond(1);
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

// What the real game adds to every synthetic Shard, and how many times as much a group needs that deletes old history.
internal sealed record CapacityCorrection(string Metric, string Name, double RealGame, double Deletes)
{
    internal CapacityEstimate Apply(CapacityEstimate group, int shards) =>
        new CapacityEstimate(group.Low + (RealGame * shards), group.High + (RealGame * shards), group.Basis).Scale(Deletes);
}

internal sealed record CapacityAnswer(
    CapacitySize Size,
    IReadOnlyList<CapacityNeed> Needs,
    IReadOnlyList<CapacityAmount> Amounts,
    IReadOnlyList<CapacityRoom> Rooms,
    IReadOnlyList<CapacityCorrection> Corrections,
    IReadOnlyList<string> Missing);

// Turns the runs of the parts into what a number of players needs. docs/CAPACITY.md explains every step.
internal sealed class CapacityCalculation(IReadOnlyList<CapacityRun> all, CapacityAssumptions assumptions, double? widening = null)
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
        if (widening is null)
        {
            missing.Add("No prediction was compared with these runs, so the calculated numbers are raised by the worst miss of earlier ones.");
        }

        var corrections = Corrections(size.PlayersPerShard);
        List<CapacityNeed> needs = [];
        List<CapacityAmount> amounts = [];
        List<CapacityRoom> rooms = [];
        AddWorkers(size, needs, amounts, rooms);
        AddGroups(size, (metric, group) => corrections.Single(correction => correction.Metric == metric).Apply(group, size.PlayersPerGroup / size.PlayersPerShard), needs, amounts, rooms);
        AddDirectory(size, needs, amounts, rooms);
        AddSocial(size, needs, amounts, rooms);
        AddProxy(size, needs, amounts);
        return new(size, needs, amounts,
            [.. rooms.OrderBy(room => !room.LimitFound).ThenBy(room => room.Times)],
            corrections, [.. missing.Distinct()]);
    }

    // The two things that a synthetic group lacks, for each value by itself and never less than nothing: the
    // game's own work, such as deaths, corpses, quests and vendors, and deleting the history that got too old.
    private CapacityCorrection[] Corrections(int playersPerShard)
    {
        CapacityRun[] Of(string part) => [.. costs.Where(run => run.Part == part)];
        // A real World and a synthetic Shard of the same size, the one closest to the size that is planned.
        var sizes = Of(CapacityPart.Worker).Select(run => run.Players)
            .Intersect(Of(CapacityPart.Group).Select(run => run.Players)).ToArray();
        if (sizes.Length == 0)
        {
            missing.Add("No comparison of the synthetic group with the real game, so the group's cost has no correction for it.");
        }

        var deleting = Of(CapacityPart.GroupWithDeletes);
        if (deleting.Length == 0)
        {
            missing.Add("No run in which old history was deleted, so the group's cost has none of it.");
        }

        CapacityCorrection Create(string metric, string name)
        {
            var size = sizes.OrderBy(players => Math.Abs(players - playersPerShard)).FirstOrDefault();
            // An amount and not a ratio, because GameService also costs something without players.
            var real = size == 0 || At(CapacityPart.Worker, metric, size) is not { } game || At(CapacityPart.Group, metric, size) is not { } synthetic
                ? 0
                : Math.Max(0, game.High - synthetic.High) * playersPerShard / size;
            var deletes = deleting.Select(run => run.Values.TryGetValue(metric, out var value)
                ? Ratio(new(value, value, CapacityBasis.Measured), At(CapacityPart.Group, metric, run.Players)) : 1).DefaultIfEmpty(1).Max();
            return new(metric, name, real, deletes);
        }

        return
        [
            Create(CapacityMetric.ServiceProcessors, "GameService's processor time"),
            Create(CapacityMetric.DatabaseProcessors, "The game database's processor time"),
            Create(CapacityMetric.WalBytes, "The game database's log"),
            Create(CapacityMetric.Transactions, "The game database's transactions")
        ];
    }

    private static double Ratio(CapacityEstimate? with, CapacityEstimate? without) =>
        with is not null && without is { High: > 0 } ? Math.Max(1, with.High / without.High) : 1;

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
            rooms.Add(PlayerRoom("Players in one Shard", size.PlayersPerShard, limit));
        }
    }

    private void AddGroups(CapacitySize size, Func<string, CapacityEstimate, CapacityEstimate> correct, List<CapacityNeed> needs, List<CapacityAmount> amounts, List<CapacityRoom> rooms)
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
        service = correct(CapacityMetric.ServiceProcessors, service) + joining;
        database = correct(CapacityMetric.DatabaseProcessors, database) + joiningDatabase;
        needs.Add(CreatePairs("GameService, two processes per Shard Group", size.Groups, service,
            At(CapacityPart.Group, CapacityMetric.ServiceMegabytes, players)!.High, "Each process has room for the whole group, so that one can stop"));
        needs.Add(CreateDatabase("Game database, one per Shard Group", size.Groups, database));
        rooms.Add(DatabaseRoom("Game database of a group", database));
        if (Limit([CapacityPart.Group, CapacityPart.GroupWithDeletes]) is { } limit)
        {
            rooms.Add(PlayerRoom("Players in one Shard Group", players, limit));
        }

        var wal = correct(CapacityMetric.WalBytes, At(CapacityPart.Group, CapacityMetric.WalBytes, players)!) + Joins(CapacityMetric.JoinWalBytes, players).Scale(joins);
        amounts.Add(new("Database log written, one group", wal.Scale(1 / Megabits), "MB/s"));
        amounts.Add(new("Database transactions, one group", correct(CapacityMetric.Transactions, At(CapacityPart.Group, CapacityMetric.Transactions, players)!), "a second"));
        if (At(CapacityPart.Group, CapacityMetric.HistoryBytesPerPlayerHour, players) is not null)
        {
            // Per player hour, so it does not grow with the number of players and is never on a line.
            var hours = players * assumptions.AverageShareOfPeak * 24;
            var results = At(CapacityPart.Group, CapacityMetric.ItemResultBytesPerPlayerHour, players) is null
                ? CapacityEstimate.Zero
                : PerPlayer(CapacityMetric.ItemResultBytesPerPlayerHour, players).Scale(hours * assumptions.ItemResultDays / Gigabyte);
            amounts.Add(new("History kept, one group",
                PerPlayer(CapacityMetric.HistoryBytesPerPlayerHour, players).Scale(hours * assumptions.HistoryDays / Gigabyte)
                + results
                + PerPlayer(CapacityMetric.JoinHistoryBytes, players).Scale(
                    hours * assumptions.HistoryDays * assumptions.JoinsPerVisit * 60 / assumptions.VisitMinutes / Gigabyte), "GB"));
            // Only the real Worlds sell and buy.
            if (At(CapacityPart.Worker, CapacityMetric.KeptBytesPerPlayerHour, size.PlayersPerShard) is { } kept)
            {
                amounts.Add(new("Growth without an end, one group", kept.Scale(hours * 30 / Gigabyte) with { Basis = CapacityBasis.Multiplied }, "GB a month"));
            }
        }
    }

    private void AddDirectory(CapacitySize size, List<CapacityNeed> needs, List<CapacityAmount> amounts, List<CapacityRoom> rooms)
    {
        // A rush needs the visits of more players than are online.
        var visits = size.Players * assumptions.RushFactor;
        var runs = ForGroups(CapacityPart.DirectoryVisits, size.Groups);
        // The run with the most traffic, which says more than one where the service mostly waited.
        var history = costs.Where(run => run.Part == CapacityPart.DirectoryWithHistory).MaxBy(run => run.Players);
        if (history is null)
        {
            missing.Add("No run with old logins in the directory's tables, so its cost has nothing for them.");
        }

        // The runs with few and with many Shard Groups lack the history. This is what it does at the same traffic.
        CapacityEstimate? Visits(string metric) => CapacityLine.At(runs, metric, visits)?.Scale(history is null ? 1 : Ratio(
            new(history.Values[metric], history.Values[metric], CapacityBasis.Measured),
            CapacityLine.At(costs.Where(run => run.Part == CapacityPart.DirectoryVisits && run.Groups == history.Groups), metric, history.Players)));
        var service = Require(Visits(CapacityMetric.ServiceProcessors), CapacityPart.DirectoryVisits);
        var logins = costs.Where(run => run.Part == CapacityPart.DirectoryLogins && run.Values.GetValueOrDefault(CapacityMetric.PerSecond) > 0).ToArray();
        if (logins.Length == 0)
        {
            missing.Add($"No usable run of {CapacityPart.DirectoryLogins}.");
        }

        if (service is null || logins.Length == 0)
        {
            return;
        }

        // Every run had the same players online, whatever the traffic.
        var online = runs.Max(run => run.Online);
        var more = online > 0 ? Math.Max(1, (double)size.Players / online) : 1;
        if (more > 1)
        {
            service = service with { Basis = CapacityBasis.Extrapolated };
        }

        CapacityEstimate PerLogin(string metric) => new(
            logins.Min(run => run.Values[metric] / run.Values[CapacityMetric.PerSecond]),
            logins.Max(run => run.Values[metric] / run.Values[CapacityMetric.PerSecond]),
            CapacityBasis.Multiplied);
        var rush = assumptions.RushLoginsPerSecond(size.Players);
        var hashing = PerLogin(CapacityMetric.ServiceProcessors).Scale(rush);
        var database = Visits(CapacityMetric.DatabaseProcessors)! with { Basis = service.Basis } + PerLogin(CapacityMetric.DatabaseProcessors).Scale(rush);
        var redis = CapacityLine.At(runs, CapacityMetric.RedisProcessors, visits)! with { Basis = service.Basis } + PerLogin(CapacityMetric.RedisProcessors).Scale(rush);
        var megabytes = runs.Max(run => run.Values[CapacityMetric.ServiceMegabytes] / run.Instances);
        needs.Add(CreateService("DirectoryService", service + hashing, megabytes,
            string.Create(CultureInfo.InvariantCulture, $"{hashing.High:0.0} of its processors check passwords, {rush:0} a second")));
        needs.Add(CreateDatabase("Directory database", 1, database));
        var oneRedis = redis.High * Widened(redis) * assumptions.SlowerServerFactor <= 1;
        needs.Add((oneRedis ? CreateNeed : (Func<string, int, CapacityEstimate, double, string, CapacityNeed>)DoesNotFit)("Redis", 1, redis, runs.Max(run => run.Values[CapacityMetric.RedisMegabytes]) * more, "Works on one processor and has no copy"));
        rooms.Add(DatabaseRoom("Directory database", database));
        rooms.Add(new("Redis", Slower(redis), 1, "processors", "Calculated from its processor time: Redis works on one processor"));
        if (Limit([CapacityPart.DirectoryVisits], size.Groups) is { } limit)
        {
            rooms.Add(PlayerRoom("Visits of players in DirectoryService", visits, limit));
        }

        amounts.Add(new("Directory database log written", (Visits(CapacityMetric.WalBytes)! + PerLogin(CapacityMetric.WalBytes).Scale(rush)).Scale(1 / Megabits), "MB/s"));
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
        if (!runs.Any(one => one.Instances == 1 && several.Any(two => two.Players == one.Players)))
        {
            missing.Add("No run of one and of two SocialService processes at the same size, so more processes cost nothing extra here.");
        }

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
        if (Limit([CapacityPart.Social], instances: 2) is { } limit)
        {
            rooms.Add(PlayerRoom("Players in SocialService", size.Players, limit));
        }
    }

    // The cost with this many processes, as a part of the cost with two.
    private double Spread(CapacityRun[] runs, string metric, int processes)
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

        // Every change goes once to each other process where a friend is. With two that is one process, and
        // with several it is nearly all of them until there are about as many as friends.
        double Others(int count) => (count - 1) * (1 - Math.Pow(1 - (1d / count), assumptions.FriendsPerPlayer));
        var one = ratios.Min();
        return one + ((1 - one) * Others(processes) / Others(2));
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
        // The container sends every byte twice: to the player and to the service.
        var social = At(CapacityPart.ProxySocial, CapacityMetric.BytesSent, size.Players)!.Scale(8 / Megabits);
        // The Shard list grows with the Shards. It is most of these bytes, so all of them grow here.
        var bytes = busiest.Values[CapacityMetric.BytesSent] / busiest.Values[CapacityMetric.Requests] * 8 / Megabits;
        var longer = Math.Max(1, size.Groups / (double)Math.Max(1, busiest.Groups));
        var web = new CapacityEstimate(rate.Low * bytes, rate.High * bytes * longer, longer > 1 ? CapacityBasis.Extrapolated : CapacityBasis.Multiplied);
        needs.Add(CreateService("Proxy (Caddy)", processors with { Basis = CapacityBasis.Extrapolated },
            megabytes.High / Processes(processors), "Every connection to a service with TLS", social.High + web.High));
        amounts.Add(new("Social traffic through the proxy", social, "Mbit/s, both sides"));
        amounts.Add(new("Shard and character lists through the proxy", web, "Mbit/s, both sides"));
    }

    // Widened by the worst miss of a prediction, earlier ones included, unless a run had just this size.
    private double Plan(CapacityEstimate processors) => Slower(processors) / assumptions.HighestUtilization;

    private double Slower(CapacityEstimate processors) => processors.High * Widened(processors) * assumptions.SlowerServerFactor;

    private double Widened(CapacityEstimate processors) => processors.Basis >= CapacityBasis.Between ? Math.Max(widening ?? 1, 1 + assumptions.WorstKnownMiss) : 1;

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
    private CapacityNeed CreateService(string name, CapacityEstimate processors, double megabytesEach, string note, double megabits = 0)
    {
        var processes = Processes(processors);
        var perComputer = Math.Max(1, (int)(assumptions.ComputerProcessors / assumptions.ProcessorsPerServiceProcess));
        var memory = CapacitySize.Divide(megabytesEach * processes, assumptions.ComputerMemoryGigabytes * 1024 * assumptions.HighestUtilization);
        var network = CapacitySize.Divide(megabits, assumptions.ComputerGigabits * 1000 * assumptions.HighestUtilization);
        // One computer more than memory and network need, so that one can stop.
        return new(name, processes, processors, Plan(processors), megabytesEach * processes,
            Math.Max(CapacitySize.Divide(processes, perComputer), Math.Max(memory, network) + 1), note);
    }

    // Two of each on different computers, and each of them has room for all the work.
    private CapacityNeed CreatePairs(string name, int units, CapacityEstimate each, double megabytesEach, string note)
    {
        var all = CreateNeed(name, units * 2, each, megabytesEach, note);
        return all with { Processors = each.Times(units), Computers = all.Computers is { } computers ? Math.Max(2, computers) : null };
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
        return new(name, units, each.Times(units), plan * units * 2, megabytes * units * 2, computers,
            fits == 0 ? "Does not fit on one computer" : "The plan includes a copy of every database; the memory is an assumption");
    }

    private CapacityRoom DatabaseRoom(string name, CapacityEstimate processors) => new(
        name, Slower(processors), assumptions.ComputerProcessors, "processors",
        "Calculated from its processor time: a database cannot be spread over computers");

    private CapacityNeed DoesNotFit(string name, int units, CapacityEstimate each, double megabytes, string note) =>
        new(name, units, each, Plan(each), megabytes, null, note);

    // What held here is divided by the margin for a slower processor, as every calculated need has it too.
    private CapacityRoom PlayerRoom(string name, double needed, (int Held, bool Found, string Why) limit) =>
        new(name, needed, limit.Held / assumptions.SlowerServerFactor, "players", limit.Why) { LimitFound = limit.Found };

    private CapacityEstimate Joins(string metric, int players)
    {
        var runs = costs.Where(run => run.Part == CapacityPart.Group && run.Players <= players * 1.05 && run.Values.ContainsKey(metric)).ToArray();
        if (runs.Length == 0)
        {
            missing.Add("No run measured what a World entry costs, so it is not in the cost of a group.");
            return CapacityEstimate.Zero;
        }

        return new(runs.Min(run => run.Values[metric]), runs.Max(run => run.Values[metric]), CapacityBasis.Multiplied);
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
    private (int Held, bool Found, string Why)? Limit(string[] parts, int? groups = null, int? instances = null)
    {
        var runs = all.Where(run => parts.Contains(run.Part) && run.Verdict != CapacityVerdict.Invalid
            && (instances is null || run.Instances == instances)).ToArray();
        if (groups is { } count)
        {
            runs = [.. runs.Where(run => run.Groups == NearestGroups(runs, count))];
        }

        if (runs.Length == 0)
        {
            return null;
        }

        var failed = runs.Where(run => run.Verdict == CapacityVerdict.Failed).ToArray();
        var held = runs.Where(run => run.Verdict != CapacityVerdict.Failed
            && failed.All(other => other.Players > run.Players)).Select(run => run.Players).DefaultIfEmpty(0).Max();
        var first = failed.OrderBy(run => run.Players).FirstOrDefault();
        if (first is null)
        {
            var broken = all.Where(run => parts.Contains(run.Part) && run.Verdict == CapacityVerdict.Invalid && run.Players > held)
                .OrderBy(run => run.Players).FirstOrDefault();
            return (held, false, broken is null
                ? "No run reached the limit"
                : string.Create(CultureInfo.InvariantCulture, $"Unknown: the run with {broken.Players:N0} says nothing. {string.Join(" ", broken.Reasons)}"));
        }

        // A full computer is the limit of this computer and not of the part.
        var computer = first.BusyPercent > CapacityRules.FullComputerPercent;
        // Neither is a service that had used up its processors, because it can get more of them.
        var service = first.GivenProcessors > 0 && first.Part != CapacityPart.Worker
            && first.Values.GetValueOrDefault(CapacityMetric.ServiceProcessors) > first.GivenProcessors * CapacityRules.FullService;
        var full = computer || service;
        var where = computer ? " This whole computer was full." : service ? " The service had used up the processors that it was given." : string.Empty;
        return (held, !full, string.Create(CultureInfo.InvariantCulture,
            $"{first.Players:N0} failed: {string.Join(" ", first.Reasons)}{where}"));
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
