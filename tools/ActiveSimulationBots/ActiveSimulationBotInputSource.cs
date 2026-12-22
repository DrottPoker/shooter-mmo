using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.Tools.SimulationBotClient;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.Tools.ActiveSimulationBots;

// Alternates pauses with clicks that respond to nearby players and actors.
// A destination lies in the place of the World the bot stands in, from the World's manifest, or
// in the World's bounds without it. With the World's collision loaded, each walk is planned
// around obstacles with the shared planner on a background thread, as the Unity client plans a
// click, and the bot keeps its previous path until the plan arrives. Without collision, or when
// the worker runs another collision revision, a walk is a straight line that the worker's
// collision stops.
public sealed class ActiveSimulationBotInputSource : ISimulationBotInputSource
{
    private const double BoundsMargin = 1d;

    // The planner searches 64 meters from the start, so planned walks stay inside that.
    private const double MaximumPlannedWalkDistance = 60d;

    // Stays below the worker's 256 meter path limit for any behavior duration.
    private const double MaximumStraightWalkDistance = 200d;

    private readonly ActiveSimulationBotOptions options;
    private readonly SimulationBotNavigation? navigation;
    private readonly WorldManifestDocument? world;
    private readonly Random random;
    private readonly SimulationBotWalk walk;
    private readonly SimulationBotWorldView? view;
    private SimulationBotPosition? home;
    private uint nextBehaviorTick;
    private uint lastPathId;
    private RealtimeMovementPath? currentPath;
    private Task<MovementPathPlan>? pendingPlan;

    public ActiveSimulationBotInputSource(
        ActiveSimulationBotOptions options,
        int botIndex,
        SimulationBotNavigation? navigation = null,
        WorldManifestDocument? world = null,
        SimulationBotWorldView? view = null)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.navigation = navigation;
        this.world = world;
        random = new Random(RandomSeed(options.Seed, botIndex));
        walk = new SimulationBotWalk(random);
        this.view = view;
    }

    public int PlannedWalks { get; private set; }

    public int StraightWalks { get; private set; }

    public RealtimeMovementPath? SelectPath(
        uint clientTick,
        RealtimeJoinAccepted joinedSession,
        SimulationBotPosition position)
    {
        home ??= position;
        if (pendingPlan is { IsCompleted: true } completed)
        {
            pendingPlan = null;
            ApplyPlan(completed, position);
        }

        if (nextBehaviorTick == 0 || clientTick >= nextBehaviorTick)
        {
            SelectBehavior(clientTick, joinedSession, position);
        }

        return currentPath;
    }

    private void SelectBehavior(
        uint clientTick,
        RealtimeJoinAccepted joinedSession,
        SimulationBotPosition position)
    {
        var settings = joinedSession.MovementSettings;
        var durationSeconds = RandomBetween(
            options.MinimumBehaviorDuration.TotalSeconds,
            options.MaximumBehaviorDuration.TotalSeconds);
        var durationTicks = Math.Max(1u, (uint)Math.Round(durationSeconds * settings.TickRateHz));
        nextBehaviorTick = clientTick + durationTicks;
        pendingPlan = null;
        if (random.NextDouble() < options.IdleChance)
        {
            currentPath = null;
            return;
        }

        var planned = navigation is not null
            && string.Equals(
                navigation.CollisionWorld.Revision,
                joinedSession.CollisionRevision,
                StringComparison.Ordinal);
        var area = SimulationBotWalkArea.Around(world, settings, position.X, position.Z);
        if (options.WanderRadiusMeters > 0d && home is { } start)
        {
            area = area.Near(start.X, start.Z, (float)options.WanderRadiusMeters);
        }

        var (_, x, z) = walk.Choose(
            position,
            area,
            BoundsMargin,
            settings.WalkSpeed * durationSeconds,
            planned ? MaximumPlannedWalkDistance : MaximumStraightWalkDistance,
            view);
        if (planned)
        {
            pendingPlan = navigation!.TryPlan(
                settings,
                new SimulationVector3(position.X, position.Y, position.Z),
                new SimulationVector3(x, position.Y, z));
            if (pendingPlan is null)
            {
                // The planners are busy; this bot stands until its next behavior.
                currentPath = null;
            }

            return;
        }

        RealtimeMovementPathWaypoint[] straight = [new RealtimeMovementPathWaypoint(x, position.Y, z)];
        if (LeavesHome(position, straight))
        {
            currentPath = null;
            return;
        }

        StraightWalks++;
        currentPath = new RealtimeMovementPath(NextPathId(), straight);
    }

    // A bot with a wander radius takes no portal: it stands until its next behavior instead.
    private bool LeavesHome(SimulationBotPosition position, IReadOnlyList<RealtimeMovementPathWaypoint> waypoints) =>
        options.WanderRadiusMeters > 0d && SimulationBotWalkArea.PassesPortal(world, position, waypoints);

    private void ApplyPlan(Task<MovementPathPlan> completed, SimulationBotPosition position)
    {
        var plan = completed.IsCompletedSuccessfully ? completed.Result : null;
        if (plan is null || plan.Status == MovementPathPlanStatus.NoPath || plan.Waypoints.Count == 0)
        {
            currentPath = null;
            return;
        }

        var waypoints = new RealtimeMovementPathWaypoint[plan.Waypoints.Count];
        for (var index = 0; index < waypoints.Length; index++)
        {
            var waypoint = plan.Waypoints[index];
            waypoints[index] = new RealtimeMovementPathWaypoint(waypoint.X, waypoint.Y, waypoint.Z);
        }

        if (LeavesHome(position, waypoints))
        {
            currentPath = null;
            return;
        }

        PlannedWalks++;
        currentPath = new RealtimeMovementPath(NextPathId(), waypoints);
    }

    private uint NextPathId()
    {
        unchecked
        {
            lastPathId++;
        }

        if (lastPathId == 0)
        {
            lastPathId = 1;
        }

        return lastPathId;
    }

    // The same seed gives a bot the same walks in every run. System.HashCode is seeded per
    // process, so it gave every run other walks.
    private static int RandomSeed(int seed, int botIndex)
    {
        return unchecked((int)(((uint)seed * 0x9E3779B1u) ^ ((uint)botIndex * 0x85EBCA6Bu)));
    }

    private double RandomBetween(double minimum, double maximum)
    {
        return minimum + ((maximum - minimum) * random.NextDouble());
    }
}
