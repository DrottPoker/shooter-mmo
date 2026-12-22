using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.Tools.SimulationBotClient;

// The rectangle a bot picks its random walks in: the place of the World it stands in, so a walk
// never heads into the empty part of the World's bounds between the surface and the underground
// places, or the World's bounds when the bot stands in no place or the World's manifest is
// unknown. Both bot tools use this one rule.
public readonly record struct SimulationBotWalkArea(float MinimumX, float MaximumX, float MinimumZ, float MaximumZ)
{
    // How far a walk passes a portal, for a character that is pushed aside on its way.
    private const float PortalClearance = 1f;

    public static SimulationBotWalkArea Around(
        WorldManifestDocument? world,
        RealtimeMovementSettings movement,
        float x,
        float z)
    {
        ArgumentNullException.ThrowIfNull(movement);
        if (world is not null)
        {
            var place = WorldPlaces.FindPlace(world, x, z);
            if (place >= 0)
            {
                var bounds = world.places[place].bounds;
                return new SimulationBotWalkArea(bounds.minimumX, bounds.maximumX, bounds.minimumZ, bounds.maximumZ);
            }
        }

        return new SimulationBotWalkArea(movement.MinimumX, movement.MaximumX, movement.MinimumZ, movement.MaximumZ);
    }

    // The part of the area within the radius of a home on both axes. The whole area when home lies
    // outside it, as after a portal.
    public SimulationBotWalkArea Near(float x, float z, float radius)
    {
        if (x < MinimumX || x > MaximumX || z < MinimumZ || z > MaximumZ)
        {
            return this;
        }

        return new SimulationBotWalkArea(
            Math.Max(MinimumX, x - radius),
            Math.Min(MaximumX, x + radius),
            Math.Max(MinimumZ, z - radius),
            Math.Min(MaximumZ, z + radius));
    }

    // Whether a walk from a position through the waypoints passes the volume of a portal, seen from above.
    public static bool PassesPortal(
        WorldManifestDocument? world,
        SimulationBotPosition from,
        IReadOnlyList<RealtimeMovementPathWaypoint> waypoints)
    {
        ArgumentNullException.ThrowIfNull(waypoints);
        foreach (var end in (world?.transitions ?? []).SelectMany(transition => transition.ends))
        {
            if (!WorldPlaces.CanBeEntered(end))
            {
                continue;
            }

            var (x, z) = (from.X, from.Z);
            foreach (var waypoint in waypoints)
            {
                if (Crosses(end.volume, x, z, waypoint.X, waypoint.Z))
                {
                    return true;
                }

                (x, z) = (waypoint.X, waypoint.Z);
            }
        }

        return false;
    }

    // The point moved into the area, at least the margin inside its edges, or onto its middle
    // on an axis where the area is narrower than two margins.
    public (float X, float Z) Clamp(double x, double z, double margin)
    {
        return ((float)ClampAxis(x, MinimumX, MaximumX, margin), (float)ClampAxis(z, MinimumZ, MaximumZ, margin));
    }

    private static bool Crosses(WorldVolumeDocument volume, float fromX, float fromZ, float toX, float toZ)
    {
        var (enter, leave) = (0f, 1f);
        return Narrow(fromX, toX, volume.minimumX, volume.maximumX, ref enter, ref leave)
            && Narrow(fromZ, toZ, volume.minimumZ, volume.maximumZ, ref enter, ref leave);
    }

    // Narrows the share of a stretch to the part inside the volume on one axis, false when none is left.
    private static bool Narrow(float from, float to, float minimum, float maximum, ref float enter, ref float leave)
    {
        (minimum, maximum) = (minimum - PortalClearance, maximum + PortalClearance);
        var length = to - from;
        if (length == 0f)
        {
            return from >= minimum && from <= maximum;
        }

        var (first, second) = ((minimum - from) / length, (maximum - from) / length);
        enter = Math.Max(enter, Math.Min(first, second));
        leave = Math.Min(leave, Math.Max(first, second));
        return enter <= leave;
    }

    private static double ClampAxis(double value, float minimum, float maximum, double margin)
    {
        var low = minimum + margin;
        var high = maximum - margin;
        return low > high ? (minimum + (double)maximum) * 0.5d : Math.Clamp(value, low, high);
    }
}
