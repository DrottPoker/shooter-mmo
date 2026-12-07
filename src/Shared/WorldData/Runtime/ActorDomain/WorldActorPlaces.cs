using System;
using System.Collections.Generic;
using System.Globalization;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.WorldData.Actors
{
    // Checks that one World's compiled spawns fit the places of its manifest: every placed actor
    // stands in a place, and every point of its patrol lies in that same place. A transition is
    // the only way between places, and an actor never takes one.
    public static class WorldActorPlaces
    {
        // The manifest must be valid. Throws WorldActorValidationException naming each actor
        // that breaks a rule.
        public static void Validate(
            WorldActorSpawnRuntimeDocument spawns,
            WorldManifestDocument manifest)
        {
            if (spawns == null)
            {
                throw new ArgumentNullException(nameof(spawns));
            }

            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            var errors = new List<string>();
            if (!string.Equals(spawns.WorldId, manifest.worldId, StringComparison.Ordinal))
            {
                errors.Add("spawns of World '" + spawns.WorldId
                    + "' cannot be checked against the manifest of World '"
                    + manifest.worldId + "'.");
                throw new WorldActorValidationException(errors);
            }

            var patrolsById = new Dictionary<string, WorldActorPatrolPathDefinition>(
                StringComparer.Ordinal);
            foreach (var patrol in spawns.PatrolPaths ?? Array.Empty<WorldActorPatrolPathDefinition>())
            {
                if (patrol != null && patrol.Id != null && !patrolsById.ContainsKey(patrol.Id))
                {
                    patrolsById.Add(patrol.Id, patrol);
                }
            }

            foreach (var instance in spawns.SpawnInstances
                ?? Array.Empty<WorldActorSpawnInstanceDefinition>())
            {
                if (instance == null)
                {
                    continue;
                }

                var actor = "actor " + instance.ActorId + " at spawn " + instance.Id;
                var placeIndex = WorldPlaces.FindPlace(manifest, instance.X, instance.Z);
                if (placeIndex < 0)
                {
                    errors.Add(actor + " stands at " + Point(instance.X, instance.Z)
                        + ", which lies in no place of World '" + manifest.worldId + "'.");
                }

                if (string.IsNullOrEmpty(instance.PatrolPathId)
                    || !patrolsById.TryGetValue(instance.PatrolPathId, out var patrol)
                    || patrol.Points == null)
                {
                    continue;
                }

                for (var pointIndex = 0; pointIndex < patrol.Points.Length; pointIndex++)
                {
                    var point = patrol.Points[pointIndex];
                    if (point == null)
                    {
                        continue;
                    }

                    var pointPlace = WorldPlaces.FindPlace(manifest, point.X, point.Z);
                    var pointName = "point " + pointIndex.ToString(CultureInfo.InvariantCulture)
                        + " of patrol " + patrol.Id + " at " + Point(point.X, point.Z);
                    if (pointPlace < 0)
                    {
                        errors.Add(actor + " patrols through " + pointName
                            + ", which lies in no place of World '" + manifest.worldId + "'.");
                    }
                    else if (placeIndex >= 0 && pointPlace != placeIndex)
                    {
                        errors.Add(actor + " stands in place '" + manifest.places[placeIndex].id
                            + "' but patrols through " + pointName + " in place '"
                            + manifest.places[pointPlace].id + "'.");
                    }
                }
            }

            if (errors.Count > 0)
            {
                throw new WorldActorValidationException(errors);
            }
        }

        private static string Point(float x, float z)
        {
            return "(" + x.ToString("0.###", CultureInfo.InvariantCulture) + ", "
                + z.ToString("0.###", CultureInfo.InvariantCulture) + ")";
        }
    }
}
