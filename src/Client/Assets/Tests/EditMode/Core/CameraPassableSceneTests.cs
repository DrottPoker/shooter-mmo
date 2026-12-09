using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mmorpg.Client.Tests.EditMode
{
    // Which things of the development Worlds the orbit camera passes: exactly the small single
    // things the builders mark CameraPassable, and never a world barrier such as the ground, a
    // terrain, a wall, big rock, or a building.
    public sealed class CameraPassableSceneTests
    {
        private const string DevelopmentWorld1ScenePath = "Assets/Scenes/DevelopmentWorld1.unity";
        private const string DevelopmentWorld2ScenePath = "Assets/Scenes/DevelopmentWorld2.unity";

        // The largest horizontal side of a box the camera may pass, so a wall or a floor is never
        // marked by mistake.
        private const float LargestPassableSide = 6f;

        private static readonly string[] World1Things =
        {
            "PillarNorthWest", "PillarNorthEast", "PillarSouthWest", "PillarSouthEast",
            "LowCoverWest", "LowCoverEast", "HighCoverWest", "HighCoverEast"
        };

        private static readonly string[] World2Things =
        {
            "Crate01", "Crate02", "Crate03", "Crate04",
            "QuarryBoulder01", "QuarryBoulder02",
            "FullCover-8_-8", "FullCover8_-8", "FullCover-8_8", "FullCover8_8",
            "LowCoverNorth", "LowCoverSouth",
            "Pillar16_16", "Pillar28_16", "Pillar16_28", "Pillar28_28"
        };

        // World barriers the camera stops at, each with every collider below it: by its name, or
        // by the end of its path where the name is not unique.
        private static readonly string[] World2Barriers =
        {
            "Environment/Ground", "Boundaries", "TownWalls", "QuarryWallSouth", "QuarryWallEast", "Town/PilotKeep", "ServiceHall",
            "LairRock01", "LairRock02", "LairRock03", "LairRock04", "LairRock05", "LairRock06", "LairRock07"
        };

        private static readonly string[] World1Barriers =
        {
            "Environment/Ground", "Boundaries", "Booth", "Platform",
            "PenNorthWall", "PenSouthWall", "PenEastWallNorth", "PenEastWallSouth"
        };

        [Test]
        public void DevelopmentWorldOneMarksItsSignsPillarsAndCover()
        {
            WithScene(DevelopmentWorld1ScenePath, scene =>
            {
                var all = Transforms(scene);
                var signs = Signs(all);
                Assert.That(signs.Length, Is.EqualTo(3), "the booth's, the field's, and the pen's sign");
                Assert.That(Trees(all), Is.Empty);
                AssertMarkedExactly(scene, signs.Concat(Named(all, World1Things)));
                AssertBarriersUnmarked(scene, World1Barriers);
                AssertPassableBoxesAreSmall(scene);
            });
        }

        [Test]
        public void DevelopmentWorldTwoMarksItsTreesSignsCratesBouldersCoverAndPillars()
        {
            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                var all = Transforms(scene);
                var trees = Trees(all);
                Assert.That(trees.Length, Is.EqualTo(22), "16 in the wolf woods and 6 on the meadow");
                var signs = Signs(all);
                Assert.That(signs, Is.Not.Empty);
                AssertMarkedExactly(scene, trees.Concat(signs).Concat(Named(all, World2Things)));
                AssertBarriersUnmarked(scene, World2Barriers);
                AssertPassableBoxesAreSmall(scene);
            });
        }

        // The things the camera passes are exactly the expected ones, each marked on its own root.
        private static void AssertMarkedExactly(Scene scene, IEnumerable<Transform> expected)
        {
            var marked = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<CameraPassable>(true))
                .Select(mark => mark.transform)
                .ToArray();
            Assert.That(
                marked.Select(Path).OrderBy(path => path),
                Is.EqualTo(expected.Select(Path).Distinct().OrderBy(path => path)));
        }

        // No terrain, no mesh collider, and no collider of a named barrier lies below a mark.
        private static void AssertBarriersUnmarked(Scene scene, string[] barriers)
        {
            var all = Transforms(scene);
            var colliders = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Collider>(true))
                .ToArray();
            foreach (var collider in colliders.Where(collider => collider is TerrainCollider || collider is MeshCollider))
            {
                Assert.That(collider.GetComponentInParent<CameraPassable>(true), Is.Null, Path(collider.transform));
            }

            foreach (var barrier in barriers)
            {
                var found = all.Where(candidate => ("/" + Path(candidate)).EndsWith("/" + barrier)).ToArray();
                Assert.That(found.Length, Is.EqualTo(1), barrier);
                var below = found[0].GetComponentsInChildren<Collider>(true);
                Assert.That(below, Is.Not.Empty, barrier);
                foreach (var collider in below)
                {
                    Assert.That(collider.GetComponentInParent<CameraPassable>(true), Is.Null, Path(collider.transform));
                }
            }
        }

        // Every collider below a mark is an upright box whose two horizontal sides are at most
        // LargestPassableSide.
        private static void AssertPassableBoxesAreSmall(Scene scene)
        {
            var colliders = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Collider>(true))
                .Where(collider => collider.GetComponentInParent<CameraPassable>(true) != null)
                .ToArray();
            Assert.That(colliders, Is.Not.Empty);
            foreach (var collider in colliders)
            {
                var path = Path(collider.transform);
                Assert.That(collider, Is.InstanceOf<BoxCollider>(), path);
                Assert.That(Vector3.Angle(collider.transform.up, Vector3.up), Is.LessThan(0.01f), path + " stands upright");
                var size = Vector3.Scale(((BoxCollider)collider).size, collider.transform.lossyScale);
                Assert.That(Mathf.Abs(size.x), Is.LessThanOrEqualTo(LargestPassableSide + 0.0001f), path);
                Assert.That(Mathf.Abs(size.z), Is.LessThanOrEqualTo(LargestPassableSide + 0.0001f), path);
            }
        }

        // A tree is a group with a trunk and a crown, a sign a group with two posts and a board.
        private static Transform[] Trees(Transform[] all)
        {
            return all.Where(candidate => HasChildren(candidate, "Trunk", "Crown")).ToArray();
        }

        private static Transform[] Signs(Transform[] all)
        {
            return all.Where(candidate => HasChildren(candidate, "WestPost", "EastPost", "Board")).ToArray();
        }

        private static bool HasChildren(Transform candidate, params string[] names)
        {
            return names.All(name => candidate.Find(name) != null);
        }

        private static IEnumerable<Transform> Named(Transform[] all, params string[] names)
        {
            foreach (var name in names)
            {
                var found = all.Where(candidate => candidate.name == name).ToArray();
                Assert.That(found.Length, Is.EqualTo(1), name);
                yield return found[0];
            }
        }

        private static Transform[] Transforms(Scene scene)
        {
            return scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .ToArray();
        }

        private static string Path(Transform transform)
        {
            return transform.parent == null ? transform.name : Path(transform.parent) + "/" + transform.name;
        }

        private static void WithScene(string scenePath, System.Action<Scene> assertions)
        {
            var scene = SceneManager.GetSceneByPath(scenePath);
            var openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest)
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            }

            try
            {
                assertions(scene);
            }
            finally
            {
                if (openedForTest)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }
    }
}
