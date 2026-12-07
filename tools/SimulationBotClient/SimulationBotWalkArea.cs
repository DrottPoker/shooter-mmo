using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.Tools.SimulationBotClient;

// The rectangle a bot picks its random walks in: the place of the World it stands in, so a walk
// never heads into the empty part of the World's bounds between the surface and the underground
// places, or the World's bounds when the bot stands in no place or the World's manifest is
// unknown. Both bot tools use this one rule.
public readonly record struct SimulationBotWalkArea(float MinimumX, float MaximumX, float MinimumZ, float MaximumZ)
{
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

    // The point moved into the area, at least the margin inside its edges, or onto its middle
    // on an axis where the area is narrower than two margins.
    public (float X, float Z) Clamp(double x, double z, double margin)
    {
        return ((float)ClampAxis(x, MinimumX, MaximumX, margin), (float)ClampAxis(z, MinimumZ, MaximumZ, margin));
    }

    private static double ClampAxis(double value, float minimum, float maximum, double margin)
    {
        var low = minimum + margin;
        var high = maximum - margin;
        return low > high ? (minimum + (double)maximum) * 0.5d : Math.Clamp(value, low, high);
    }
}
