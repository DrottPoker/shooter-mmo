using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // A building's model imports as a building that collides and opens: BuildingModelImport turns
    // its collider proxies into colliders without a renderer, gives its light objects the lights of
    // its export record, reads its footprints, and configures its BuildingCutaway; its materials
    // repeat the painted tiles of its record; see docs/ART_PIPELINE.md, Buildings.
    public sealed class BuildingModelImportTests
    {
        private const string KeepAsset = "art/Buildings/PilotKeep";

        private static GameObject ModelOf(ArtAssetManifest manifest)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(manifest.UnityTargetPath);
            Assert.That(model, Is.Not.Null, manifest.UnityTargetPath);
            return model;
        }

        private static BuildingCutawayWall Wall(BuildingCutaway cutaway, string name)
        {
            return cutaway.Storeys.SelectMany(storey => storey.Walls).Single(wall => wall.CutRoot.parent.name == name);
        }

        [Test]
        public void EveryBuildingImportsWithColliderProxiesAndACutawayThatValidates()
        {
            var buildings = ArtAssetManifests.Buildings();
            Assert.That(buildings.Select(building => building.AssetPath), Does.Contain(KeepAsset));
            foreach (var manifest in buildings)
            {
                var path = manifest.UnityTargetPath;
                var model = ModelOf(manifest);
                var cutaway = model.GetComponent<BuildingCutaway>();
                Assert.That(cutaway, Is.Not.Null, path);
                Assert.That(cutaway.TryValidate(out var error), Is.True, path + ": " + error);

                // Colliders sit on the proxies only, which draw nothing, and the footprints are gone.
                var transforms = model.GetComponentsInChildren<Transform>(true);
                Assert.That(transforms.Where(transform => transform.name.StartsWith("Footprint_", StringComparison.Ordinal)), Is.Empty, path);
                foreach (var collider in model.GetComponentsInChildren<Collider>(true))
                {
                    var name = path + " " + collider.name;
                    var box = collider.name.StartsWith(BuildingModelImport.BoxPrefix, StringComparison.Ordinal);
                    var mesh = collider.name.StartsWith(BuildingModelImport.MeshPrefix, StringComparison.Ordinal);
                    Assert.That(box ? collider is BoxCollider : mesh && collider is MeshCollider meshCollider && !meshCollider.convex,
                        Is.True, name);
                    Assert.That(collider.enabled && !collider.isTrigger, Is.True, name);
                }

                foreach (var proxy in transforms.Where(transform => transform.name.StartsWith("Col_", StringComparison.Ordinal)))
                {
                    var name = path + " " + proxy.name;
                    Assert.That(proxy.GetComponent<Collider>(), Is.Not.Null, name);
                    Assert.That(proxy.GetComponent<Renderer>(), Is.Null, name);
                    Assert.That(proxy.GetComponent<MeshFilter>(), Is.Null, name);
                }

                // Every footprint is the outline in one piece: its triangles wind one way, and its
                // border, the edges of one triangle only, passes each corner once.
                foreach (var storey in cutaway.Storeys)
                {
                    var name = path + " " + storey.Root.name;
                    var points = storey.Footprint;
                    var signs = new HashSet<int>();
                    var edges = new Dictionary<(Vector2, Vector2), int>();
                    for (var index = 0; index < points.Length; index += 3)
                    {
                        var a = points[index];
                        var b = points[index + 1];
                        var c = points[index + 2];
                        var area = ((b.x - a.x) * (c.y - a.y)) - ((b.y - a.y) * (c.x - a.x));
                        Assert.That(Mathf.Abs(area), Is.GreaterThan(1e-6f), name);
                        signs.Add(Math.Sign(area));
                        foreach (var (from, to) in new[] { (a, b), (b, c), (c, a) })
                        {
                            var key = from.x < to.x || (from.x == to.x && from.y < to.y) ? (from, to) : (to, from);
                            edges[key] = edges.TryGetValue(key, out var count) ? count + 1 : 1;
                        }
                    }

                    Assert.That(signs.Count, Is.EqualTo(1), name + " has triangles that fold over");
                    var border = edges.Where(edge => edge.Value == 1).Select(edge => edge.Key).ToArray();
                    Assert.That(border.Length, Is.EqualTo(points.Distinct().Count()), name);
                    Assert.That(
                        border.SelectMany(edge => new[] { edge.Item1, edge.Item2 }).GroupBy(point => point).All(group => group.Count() == 2),
                        Is.True,
                        name);
                }
            }
        }

        [Test]
        public void TheKeepHasItsStoreysWallsAndColliders()
        {
            var model = ModelOf(ArtAssetManifests.LoadAsset(KeepAsset));
            var cutaway = model.GetComponent<BuildingCutaway>();
            Assert.That(
                cutaway.Storeys.Select(storey => storey.Root.name),
                Is.EqualTo(new[] { "Storey_0_Ground", "Storey_1_Upper", "Storey_2_Top", "Storey_3_TowerRoof" }));
            Assert.That(cutaway.Storeys.Select(storey => storey.FloorHeight), Is.EqualTo(new[] { 0f, 3.6f, 7.2f, 10.8f }).Within(0.0001f));

            // The ground and the upper floor each have five straight outer walls and six pieces of the
            // tower outside the keep, with the hall's or the chamber's partition and the three tower
            // pieces inside the keep; the tower's top room has the tower's eight pieces.
            Assert.That(cutaway.Storeys.Select(storey => storey.Walls.Count(wall => wall.Exterior)), Is.EqualTo(new[] { 11, 11, 8, 0 }));
            Assert.That(cutaway.Storeys.Select(storey => storey.Walls.Count(wall => !wall.Exterior)), Is.EqualTo(new[] { 4, 4, 0, 0 }));
            foreach (var wall in cutaway.Storeys.SelectMany(storey => storey.Walls))
            {
                Assert.That(wall.CutRoot.name, Is.EqualTo(wall.CutRoot.parent.name + BuildingModelImport.UpperSuffix));
            }

            // Twelve mesh colliders: the stair rail, the upper floor, the curved stairs, the five
            // gables, the tower's floor and its cone, and the two pieces of the roof that the tower
            // and the angled wall cut, where a tilted box would reach past the drawn roof.
            // The box colliders include the ten of the cellar stair: six steps, the sill, the two
            // curbs, and the lining below the west wall.
            Assert.That(model.GetComponentsInChildren<BoxCollider>(true).Length, Is.EqualTo(132));
            Assert.That(
                model.GetComponentsInChildren<MeshCollider>(true).Select(mesh => mesh.name),
                Is.SupersetOf(new[] { "Col_Mesh_Top_RoofNorthEast", "Col_Mesh_Top_RoofSouthWest" }));
            Assert.That(model.GetComponentsInChildren<MeshCollider>(true).Length, Is.EqualTo(12));
            // The renderers include the four of the cellar stair: the steps with the sill, the two
            // curbs, and the lining.
            Assert.That(model.GetComponentsInChildren<Renderer>(true).Length, Is.EqualTo(106));

            // The model stays unreadable: the collision bake reads a mesh collider's mesh in the Editor.
            Assert.That(((ModelImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(model))).isReadable, Is.False);
            var meshCollider = model.GetComponentsInChildren<MeshCollider>(true).First();
            Assert.That(meshCollider.sharedMesh.vertices, Is.Not.Empty);
            Assert.That(meshCollider.sharedMesh.triangles, Is.Not.Empty);
        }

        // A collider's mesh is not readable at runtime, so the import stores each storey's own mesh
        // colliders as triangles in the building's space for the cutaway's cover test.
        [Test]
        public void EveryStoreyHasTheTrianglesOfItsOwnMeshColliders()
        {
            foreach (var manifest in ArtAssetManifests.Buildings())
            {
                var cutaway = ModelOf(manifest).GetComponent<BuildingCutaway>();
                foreach (var storey in cutaway.Storeys)
                {
                    AssertColliderTriangles(cutaway, storey, manifest.UnityTargetPath + " " + storey.Root.name);
                }
            }

            // The keep's stair rail, its upper floor and tower stair, its tower floor, gables, and
            // cut roof pieces, and its tower's cone.
            var keep = ModelOf(ArtAssetManifests.LoadAsset(KeepAsset)).GetComponent<BuildingCutaway>();
            Assert.That(keep.Storeys.Select(storey => storey.ColliderTriangles.Length / 3), Is.EqualTo(new[] { 132, 616, 718, 30 }));
        }

        // The storey's collider triangles are exactly the triangles of its own mesh colliders, those
        // that are enabled and solid and below no wall's cut root, in the building's space, in the
        // order of the colliders below the storey and of each mesh's triangles.
        internal static void AssertColliderTriangles(BuildingCutaway building, BuildingCutawayStorey storey, string name)
        {
            var expected = new List<Vector3>();
            foreach (var collider in storey.Root.GetComponentsInChildren<MeshCollider>(true))
            {
                var transform = collider.transform;
                if (!collider.enabled
                    || collider.isTrigger
                    || collider.sharedMesh == null
                    || storey.Walls.Any(wall => transform.IsChildOf(wall.CutRoot)))
                {
                    continue;
                }

                var vertices = collider.sharedMesh.vertices;
                expected.AddRange(collider.sharedMesh.triangles.Select(index =>
                    building.transform.InverseTransformPoint(transform.TransformPoint(vertices[index]))));
            }

            var actual = storey.ColliderTriangles;
            Assert.That(actual.Length, Is.EqualTo(expected.Count), name + " has stale collider triangles");
            var stale = Enumerable.Range(0, actual.Length)
                .Where(index => Vector3.Distance(actual[index], expected[index]) >= 0.001f)
                .Take(1);
            Assert.That(stale, Is.Empty, name + " has a stale collider triangle point at this index");
        }

        [Test]
        public void TheKeepHasTheLightsOfItsRecord()
        {
            var manifest = ArtAssetManifests.LoadAsset(KeepAsset);
            var model = ModelOf(manifest);
            var lights = model.GetComponentsInChildren<Light>(true);
            Assert.That(
                lights.Select(light => light.name).OrderBy(name => name, StringComparer.Ordinal),
                Is.EqualTo(new[] { "Light_GateTorch", "Light_HallLantern", "Light_HallTable", "Light_TowerTable", "Light_UpperStand" }));
            foreach (var light in lights)
            {
                var record = manifest.export.lights.Single(candidate => candidate.name == light.name);
                Assert.That(ColorUtility.TryParseHtmlString(record.color, out var color), Is.True, light.name);
                Assert.That(light.type, Is.EqualTo(LightType.Point), light.name);
                Assert.That(light.color, Is.EqualTo(color), light.name);
                Assert.That(light.intensity, Is.EqualTo(record.intensity), light.name);
                Assert.That(light.range, Is.EqualTo(record.range), light.name);
                Assert.That(light.shadows, Is.EqualTo(LightShadows.None), light.name);
                Assert.That(light.lightmapBakeType, Is.EqualTo(LightmapBakeType.Realtime), light.name);
                Assert.That(light.renderMode, Is.EqualTo(LightRenderMode.Auto), light.name);
                Assert.That(light.GetComponent<Renderer>(), Is.Null, light.name);
            }

            // The lantern and the torch hang on the gate wall's upper part, so they go out when it is
            // cut; the candles' lights lie below their storeys.
            Assert.That(
                lights.Where(light => light.transform.parent.name == "Wall_0_North_Upper").Select(light => light.name).OrderBy(name => name, StringComparer.Ordinal),
                Is.EqualTo(new[] { "Light_GateTorch", "Light_HallLantern" }));
            Assert.That(lights.Single(light => light.name == "Light_HallTable").transform.parent.name, Is.EqualTo("Storey_0_Ground"));
            Assert.That(lights.Single(light => light.name == "Light_UpperStand").transform.parent.name, Is.EqualTo("Storey_1_Upper"));
            Assert.That(lights.Single(light => light.name == "Light_TowerTable").transform.parent.name, Is.EqualTo("Storey_2_Top"));
        }

        [Test]
        public void TheKeepIsPaintedWithTilesThatItsUVsRepeat()
        {
            var manifest = ArtAssetManifests.LoadAsset(KeepAsset);
            var model = ModelOf(manifest);

            // Every material but the glow has its painted tile, which repeats, under a white Base Color.
            var painted = manifest.export.materials.Where(record => !string.IsNullOrEmpty(record.baseMap)).ToArray();
            Assert.That(
                painted.Select(record => record.name),
                Is.EquivalentTo(new[]
                {
                    "M_PilotKeep_Cloth", "M_PilotKeep_Floor", "M_PilotKeep_Roof", "M_PilotKeep_Stone",
                    "M_PilotKeep_StoneDark", "M_PilotKeep_Wood",
                }));
            foreach (var record in painted)
            {
                var material = ArtModelImportRules.FindProjectMaterial(record.name);
                Assert.That(material, Is.Not.Null, record.name);
                var baseMap = material.GetTexture("_BaseMap");
                Assert.That(baseMap, Is.Not.Null, record.name);
                Assert.That(baseMap.name, Is.EqualTo(record.baseMap), record.name);
                Assert.That(baseMap.wrapMode, Is.EqualTo(TextureWrapMode.Repeat), record.name);
                Assert.That(material.GetColor("_BaseColor"), Is.EqualTo(Color.white), record.name);
            }

            // Every drawn mesh has one UV channel, which the tile's material reads, and no second one.
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                Assert.That(mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0), Is.True, filter.name);
                Assert.That(mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1), Is.False, filter.name);
            }

            // The UVs are laid in meters over the tile, so a wall repeats its tile along its length.
            var wall = model.GetComponentsInChildren<MeshFilter>(true).Single(filter => filter.name == "Wall_0_North_Upper");
            var uvs = wall.sharedMesh.uv;
            Assert.That(uvs.Max(uv => uv.x) - uvs.Min(uv => uv.x), Is.GreaterThan(1f));
        }

        [Test]
        public void AnOuterWallFacesOutOfTheKeepWhereBlenderPointsItsPlusY()
        {
            var cutaway = ModelOf(ArtAssetManifests.LoadAsset(KeepAsset)).GetComponent<BuildingCutaway>();

            // Wall_0_North faces Blender +Y, which the import turns to Unity +Z, and Wall_0_West faces
            // Blender -X, which stays -X. Each origin lies on its outer face.
            var north = Wall(cutaway, "Wall_0_North");
            Assert.That(Vector3.Distance(north.OutwardNormal, Vector3.forward), Is.LessThan(0.0001f));
            Assert.That(north.OutsidePoint.z, Is.EqualTo(5f).Within(0.0001f));
            var west = Wall(cutaway, "Wall_0_West");
            Assert.That(Vector3.Distance(west.OutwardNormal, Vector3.left), Is.LessThan(0.0001f));
            Assert.That(west.OutsidePoint.x, Is.EqualTo(-7f).Within(0.0001f));
            var angled = Wall(cutaway, "Wall_0_SouthWest");
            Assert.That(Vector3.Distance(angled.OutwardNormal, new Vector3(-1f, 0f, -1f).normalized), Is.LessThan(0.0001f));

            // A point just behind every outer face lies in its storey, and one just beyond it outside,
            // but for the two pieces of the tower's top room that face the keep's roof, which the
            // footprint of that storey covers; they face away from the tower's middle.
            var towerMiddle = new Vector2(7f, 5f);
            foreach (var storey in cutaway.Storeys)
            {
                foreach (var wall in storey.Walls.Where(wall => wall.Exterior))
                {
                    var name = wall.CutRoot.parent.name;
                    Assert.That(Mathf.Abs(wall.OutwardNormal.y), Is.LessThan(0.0001f), name);
                    var behind = wall.OutsidePoint - (wall.OutwardNormal * 0.05f);
                    var beyond = wall.OutsidePoint + (wall.OutwardNormal * 0.05f);
                    Assert.That(BuildingCutawayRules.FootprintContains(storey.Footprint, new Vector2(behind.x, behind.z)), Is.True, name);
                    if (name == "Wall_2_Tower180" || name == "Wall_2_Tower225")
                    {
                        var radial = new Vector2(wall.OutsidePoint.x, wall.OutsidePoint.z) - towerMiddle;
                        Assert.That(Vector2.Dot(radial, new Vector2(wall.OutwardNormal.x, wall.OutwardNormal.z)), Is.GreaterThan(0f), name);
                        continue;
                    }

                    Assert.That(BuildingCutawayRules.FootprintContains(storey.Footprint, new Vector2(beyond.x, beyond.z)), Is.False, name);
                }
            }
        }
    }
}
