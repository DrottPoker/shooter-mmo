using Mmorpg.GameProtocol;

namespace Mmorpg.Tools.SimulationBotClient;

public enum SimulationBotWalkKind
{
    Explore,
    Continue,
    Reposition,
    Approach,
    Retreat
}

// One click at a time. Only decisions, never individual movement ticks, scan the bot's view.
public sealed class SimulationBotWalk(Random random)
{
    private double? heading;

    public (SimulationBotWalkKind Kind, float X, float Z) Choose(
        SimulationBotPosition origin,
        SimulationBotWalkArea area,
        double margin,
        double travel,
        double limit,
        SimulationBotWorldView? view)
    {
        var kind = SimulationBotWalkKind.Explore;
        var angle = random.NextDouble() * Math.Tau;
        var distance = travel * (0.75 + random.NextDouble() * 0.65);
        var choice = random.NextDouble();
        if (view is not null && Nearby(origin, view, choice < 0.2) is { } nearby)
        {
            var (point, retreat) = nearby;
            var dx = point.X - origin.X;
            var dz = point.Z - origin.Z;
            angle = Math.Atan2(dx, dz);
            if (retreat)
            {
                kind = SimulationBotWalkKind.Retreat;
                angle += Math.PI + random.NextDouble() - 0.5;
            }
            else
            {
                kind = SimulationBotWalkKind.Approach;
                distance = Math.Min(distance, Math.Sqrt(dx * dx + dz * dz) - 3);
            }
        }
        else if (choice < 0.35)
        {
            kind = SimulationBotWalkKind.Reposition;
            distance = Math.Min(distance, 1.5 + random.NextDouble() * 3);
        }
        else if (choice < 0.75 && heading is { } previous)
        {
            kind = SimulationBotWalkKind.Continue;
            angle = previous + random.NextDouble() - 0.5;
        }

        distance = Math.Min(distance, limit);
        var (x, z) = area.Clamp(origin.X + Math.Sin(angle) * distance, origin.Z + Math.Cos(angle) * distance, margin);
        // After hitting a boundary, pick a fresh direction on the next click.
        heading = Math.Abs(x - origin.X) + Math.Abs(z - origin.Z) < 1 ? null : angle;
        return (kind, x, z);
    }

    private static (SimulationBotPosition Point, bool Retreat)? Nearby(
        SimulationBotPosition origin,
        SimulationBotWorldView view,
        bool lookAround)
    {
        SimulationBotPosition? interest = null;
        SimulationBotPosition? danger = null;
        var closest = 22f * 22f;
        var threat = 9f * 9f;
        foreach (var actor in view.Actors.Values)
        {
            if (!actor.IsActive)
            {
                continue;
            }

            var squared = DistanceSquared(actor.Position, origin);
            if (actor.Aggression == RealtimeWorldActorAggression.Aggressive && squared < threat)
            {
                danger = actor.Position;
                threat = squared;
            }
            else if (lookAround && actor.Kind == RealtimeWorldActorKind.Npc && squared > 25 && squared < closest)
            {
                interest = actor.Position;
                closest = squared;
            }
        }

        if (danger is { } mob)
        {
            return (mob, true);
        }

        if (lookAround && interest is null)
        {
            foreach (var player in view.Players.Values)
            {
                var squared = DistanceSquared(player.Position, origin);
                if (squared > 25 && squared < closest)
                {
                    interest = player.Position;
                    closest = squared;
                }
            }
        }

        return interest is { } point ? (point, false) : null;
    }

    private static float DistanceSquared(SimulationBotPosition a, SimulationBotPosition b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return dx * dx + dz * dz;
    }
}
