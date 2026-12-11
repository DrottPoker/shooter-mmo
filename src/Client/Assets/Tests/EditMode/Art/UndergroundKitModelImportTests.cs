using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // An underground kit's model imports as pieces that collide, shine, and carry the values of their
    // cut: UndergroundKitModelImport turns its collider proxies into colliders without a renderer,
    // gives its light objects the lights of its export record, and gives every piece with a child
    // <Piece>_Upper an UndergroundKitPiece, with the plane of its back face for a piece of the outer
    // wall, whose marker it removes. The hierarchy is built here as the FBX import leaves it, a
    // Blender +Y its local +Z; see docs/ART_PIPELINE.md, Underground Kits.
    public sealed class UndergroundKitModelImportTests
    {
        private static readonly ArtLightRecord Torch = new ArtLightRecord { name = "Light_Torch", color = "#FF8040", intensity = 3f, range = 7f };

        private readonly List<Object> created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var item in created)
            {
                if (item != null)
                {
                    Object.DestroyImmediate(item);
                }
            }

            created.Clear();
        }

        // A kit as its FBX imports: the model root and its pieces at the origin. A length of the outer
        // wall with its base, its cut part over a box, and its marker 0.4 m behind its front, turned
        // half round so its Blender +Y, its local +Z, points out of the room; a post with its base and
        // its cut part over a box; a barrel with a box and no cut part; and a torch with its light.
        private GameObject Kit(bool wallBox = true)
        {
            var model = new GameObject("Masonry");
            created.Add(model);
            var wall = Child(model.transform, "Wall", Vector3.zero, Quaternion.identity);
            Draw(Child(wall, "Wall_Base", Vector3.zero, Quaternion.identity), Box(new Vector3(2f, 0.3f, 0.4f)));
            var upper = Child(wall, "Wall_Upper", Vector3.zero, Quaternion.identity);
            Draw(upper, Box(new Vector3(2f, 2.2f, 0.4f)));
            if (wallBox)
            {
                Draw(Child(upper, "Col_Box_Wall", new Vector3(0f, 1.25f, -0.2f), Quaternion.identity), Box(new Vector3(2f, 2.5f, 0.4f)));
            }

            Child(wall, "Outside_Wall", new Vector3(0f, 0f, -0.4f), Quaternion.Euler(0f, 180f, 0f));

            var post = Child(model.transform, "Post", Vector3.zero, Quaternion.identity);
            Draw(Child(post, "Post_Base", Vector3.zero, Quaternion.identity), Box(new Vector3(0.5f, 0.3f, 0.5f)));
            var postUpper = Child(post, "Post_Upper", Vector3.zero, Quaternion.identity);
            Draw(postUpper, Box(new Vector3(0.5f, 2.2f, 0.5f)));
            Draw(Child(postUpper, "Col_Box_Post", new Vector3(0f, 1.25f, 0f), Quaternion.identity), Box(new Vector3(0.5f, 2.5f, 0.5f)));

            var barrel = Child(model.transform, "Barrel", Vector3.zero, Quaternion.identity);
            var staves = Child(barrel, "Barrel_Staves", Vector3.zero, Quaternion.identity);
            Draw(staves, Box(new Vector3(0.7f, 1f, 0.7f)));
            Draw(Child(staves, "Col_Box_Barrel", new Vector3(0f, 0.5f, 0f), Quaternion.identity), Box(new Vector3(0.7f, 1f, 0.7f)));
            var ramp = Child(barrel, "Col_Mesh_Barrel_Ramp", Vector3.zero, Quaternion.identity);
            Draw(ramp, Box(new Vector3(1f, 0.2f, 1f)));

            var torch = Child(model.transform, "Torch", Vector3.zero, Quaternion.identity);
            var stand = Child(torch, "Torch_Stand", Vector3.zero, Quaternion.identity);
            Draw(stand, Box(new Vector3(0.2f, 2f, 0.2f)));
            Child(stand, "Light_Torch", new Vector3(0f, 1.9f, 0f), Quaternion.identity);
            return model;
        }

        private static Transform Child(Transform parent, string name, Vector3 position, Quaternion rotation)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.localPosition = position;
            child.localRotation = rotation;
            return child;
        }

        private void Draw(Transform transform, Mesh mesh)
        {
            created.Add(mesh);
            transform.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            transform.gameObject.AddComponent<MeshRenderer>();
        }

        private static Mesh Box(Vector3 size)
        {
            var half = size / 2f;
            var mesh = new Mesh
            {
                vertices = Enumerable.Range(0, 8)
                    .Select(corner => new Vector3(
                        (corner & 1) == 0 ? -half.x : half.x,
                        (corner & 2) == 0 ? -half.y : half.y,
                        (corner & 4) == 0 ? -half.z : half.z))
                    .ToArray(),
                triangles = new[] { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 },
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Transform Find(GameObject model, string name)
        {
            return model.GetComponentsInChildren<Transform>(true).SingleOrDefault(transform => transform.name == name);
        }

        [Test]
        public void APieceOfTheOuterWallGetsItsCutRootAndItsBackFaceAndLosesItsMarker()
        {
            var model = Kit();
            Assert.That(UndergroundKitModelImport.Apply(model, new[] { Torch }), Is.Empty);

            var wall = Find(model, "Wall");
            var piece = wall.GetComponent<UndergroundKitPiece>();
            Assert.That(piece, Is.Not.Null);
            Assert.That(piece.CutRoot, Is.SameAs(Find(model, "Wall_Upper")));
            Assert.That(piece.Exterior, Is.True);
            // The marker lies on the back face 0.4 m behind the front, and its Blender +Y points away
            // from the room, the piece's -Z.
            Assert.That(Vector3.Distance(piece.OutsidePoint, new Vector3(0f, 0f, -0.4f)), Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(piece.OutwardNormal, Vector3.back), Is.LessThan(0.0001f));
            Assert.That(Find(model, "Outside_Wall"), Is.Null);
            Assert.That(wall.childCount, Is.EqualTo(2));
            Assert.That(piece.TryValidate(out var error), Is.True, error);

            // The drawn parts keep their renderers.
            Assert.That(Find(model, "Wall_Base").GetComponent<MeshRenderer>(), Is.Not.Null);
            Assert.That(Find(model, "Wall_Upper").GetComponent<MeshRenderer>(), Is.Not.Null);
        }

        [Test]
        public void APostGetsItsCutRootWithoutAPlaneAndAPropNoPiece()
        {
            var model = Kit();
            Assert.That(UndergroundKitModelImport.Apply(model, new[] { Torch }), Is.Empty);

            var post = Find(model, "Post").GetComponent<UndergroundKitPiece>();
            Assert.That(post, Is.Not.Null);
            Assert.That(post.CutRoot, Is.SameAs(Find(model, "Post_Upper")));
            Assert.That(post.Exterior, Is.False);
            Assert.That(post.OutwardNormal, Is.EqualTo(Vector3.zero));

            Assert.That(Find(model, "Barrel").GetComponent<UndergroundKitPiece>(), Is.Null);
            Assert.That(Find(model, "Torch").GetComponent<UndergroundKitPiece>(), Is.Null);
            Assert.That(model.GetComponentsInChildren<UndergroundKitPiece>(true), Has.Length.EqualTo(2));
            // A kit has no cutaway and no one-sided wall of its own: a room's builder makes them.
            Assert.That(model.GetComponentsInChildren<RoomCutaway>(true), Is.Empty);
            Assert.That(model.GetComponentsInChildren<OneSidedWall>(true), Is.Empty);
        }

        [Test]
        public void ColliderProxiesBecomeCollidersAndLightsTakeTheirRecord()
        {
            var model = Kit();
            Assert.That(UndergroundKitModelImport.Apply(model, new[] { Torch }), Is.Empty);

            foreach (var name in new[] { "Col_Box_Wall", "Col_Box_Post", "Col_Box_Barrel", "Col_Mesh_Barrel_Ramp" })
            {
                var proxy = Find(model, name);
                Assert.That(proxy.GetComponent<Renderer>(), Is.Null, name);
                Assert.That(proxy.GetComponent<MeshFilter>(), Is.Null, name);
            }

            Assert.That(Find(model, "Col_Box_Wall").GetComponent<BoxCollider>().size, Is.EqualTo(new Vector3(2f, 2.5f, 0.4f)));
            var ramp = Find(model, "Col_Mesh_Barrel_Ramp").GetComponent<MeshCollider>();
            Assert.That(ramp, Is.Not.Null);
            Assert.That(ramp.convex, Is.False);

            var light = Find(model, "Light_Torch").GetComponent<Light>();
            Assert.That(light, Is.Not.Null);
            Assert.That(ColorUtility.TryParseHtmlString(Torch.color, out var color), Is.True);
            Assert.That(light.type, Is.EqualTo(LightType.Point));
            Assert.That(light.color, Is.EqualTo(color));
            Assert.That(light.intensity, Is.EqualTo(Torch.intensity));
            Assert.That(light.range, Is.EqualTo(Torch.range));
            Assert.That(light.shadows, Is.EqualTo(LightShadows.None));
        }

        [Test]
        public void ALightWithoutARecordOrARecordWithoutALightFailsTheImport()
        {
            Assert.That(UndergroundKitModelImport.Apply(Kit(), Array.Empty<ArtLightRecord>()),
                Does.Contain("Light_Torch has no record").And.Contain("export the underground kit again"));
            var lantern = new ArtLightRecord { name = "Light_Lantern", color = "#FFFFFF", intensity = 1f, range = 2f };
            Assert.That(UndergroundKitModelImport.Apply(Kit(), new[] { Torch, lantern }), Does.Contain("Light_Lantern"));
        }

        [Test]
        public void ACutPartWithoutAColliderFailsTheImport()
        {
            Assert.That(UndergroundKitModelImport.Apply(Kit(wallBox: false), new[] { Torch }),
                Is.EqualTo("Wall needs an enabled collider below its cut root Wall_Upper."));
        }

        [Test]
        public void AModelWithoutPiecesFailsTheImport()
        {
            var model = new GameObject("Empty");
            created.Add(model);
            Assert.That(UndergroundKitModelImport.Apply(model, Array.Empty<ArtLightRecord>()), Does.Contain("one or more root objects"));
        }

        [Test]
        public void TheTexturesOfAKitRepeat()
        {
            Assert.That(ArtModelImportRules.WrapModeOf(ArtModelImportRules.UndergroundKitTextureFolder + "/T_Masonry_Stone.png"),
                Is.EqualTo(TextureWrapMode.Repeat));
        }

        [Test]
        public void APieceValidatesWithACutRootOfItsOwnOverASolidCollider()
        {
            var model = Kit();
            Assert.That(UndergroundKitModelImport.Apply(model, new[] { Torch }), Is.Empty);
            var post = Find(model, "Post");
            var piece = post.GetComponent<UndergroundKitPiece>();
            var upper = Find(model, "Post_Upper");

            piece.Configure(null);
            AssertError(piece, "Post needs a cut root that is a direct child of the piece.");
            piece.Configure(post);
            AssertError(piece, "Post needs a cut root that is a direct child of the piece.");
            piece.Configure(Find(model, "Col_Box_Post"));
            AssertError(piece, "Post needs a cut root that is a direct child of the piece.");
            piece.Configure(Find(model, "Wall_Upper"));
            AssertError(piece, "Post needs a cut root that is a direct child of the piece.");

            piece.Configure(upper);
            Assert.That(piece.TryValidate(out var error), Is.True, error);
            Assert.That(error, Is.Empty);

            var collider = Find(model, "Col_Box_Post").GetComponent<BoxCollider>();
            collider.enabled = false;
            AssertError(piece, "Post needs an enabled collider below its cut root Post_Upper.");
            collider.enabled = true;
            collider.isTrigger = true;
            AssertError(piece, "Post needs an enabled collider below its cut root Post_Upper.");
            collider.isTrigger = false;
            Assert.That(piece.TryValidate(out error), Is.True, error);
        }

        [Test]
        public void APieceOfTheOuterWallNeedsAUnitNormalThatLiesFlat()
        {
            var model = Kit();
            Assert.That(UndergroundKitModelImport.Apply(model, new[] { Torch }), Is.Empty);
            var piece = Find(model, "Wall").GetComponent<UndergroundKitPiece>();
            var upper = Find(model, "Wall_Upper");
            const string expected = "Wall is a piece of the outer wall and needs a unit normal that lies flat.";

            piece.Configure(upper, Vector3.zero, Vector3.zero);
            AssertError(piece, expected);
            piece.Configure(upper, Vector3.zero, new Vector3(0f, 0f, 2f));
            AssertError(piece, expected);
            piece.Configure(upper, Vector3.zero, Vector3.up);
            AssertError(piece, expected);
            piece.Configure(upper, Vector3.zero, new Vector3(0f, 0.1f, -1f).normalized);
            AssertError(piece, expected);

            piece.Configure(upper, new Vector3(1f, 0f, -0.4f), new Vector3(1f, 0f, -1f).normalized);
            Assert.That(piece.TryValidate(out var error), Is.True, error);
            Assert.That(piece.Exterior, Is.True);
            Assert.That(piece.OutsidePoint, Is.EqualTo(new Vector3(1f, 0f, -0.4f)));

            // A piece configured again without a plane is no longer one of the outer wall.
            piece.Configure(upper);
            Assert.That(piece.Exterior, Is.False);
            Assert.That(piece.TryValidate(out error), Is.True, error);
        }

        // Every exported underground kit imports with an UndergroundKitPiece on each piece with a cut
        // part, no marker left, its colliders on its proxies, and the lights of its record.
        [Test]
        public void EveryUndergroundKitImportsWithItsPieces()
        {
            foreach (var manifest in ArtAssetManifests.UndergroundKits())
            {
                var path = manifest.UnityTargetPath;
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(model, Is.Not.Null, path);
                foreach (Transform piece in model.transform)
                {
                    var name = path + " " + piece.name;
                    var upper = piece.Find(piece.name + UndergroundKitModelImport.UpperSuffix);
                    var values = piece.GetComponent<UndergroundKitPiece>();
                    Assert.That(values != null, Is.EqualTo(upper != null), name);
                    Assert.That(piece.Find(UndergroundKitModelImport.OutsidePrefix + piece.name), Is.Null, name);
                    if (values != null)
                    {
                        Assert.That(values.CutRoot, Is.SameAs(upper), name);
                        Assert.That(values.TryValidate(out var error), Is.True, name + ": " + error);
                    }
                }

                foreach (var collider in model.GetComponentsInChildren<Collider>(true))
                {
                    var name = path + " " + collider.name;
                    var box = collider.name.StartsWith(StaticModelParts.BoxPrefix, StringComparison.Ordinal);
                    var mesh = collider.name.StartsWith(StaticModelParts.MeshPrefix, StringComparison.Ordinal);
                    Assert.That(box ? collider is BoxCollider : mesh && collider is MeshCollider meshCollider && !meshCollider.convex,
                        Is.True, name);
                    Assert.That(collider.GetComponent<Renderer>(), Is.Null, name);
                }
            }
        }

        // The masonry kit's lengths of the outer wall carry the plane of their back face, 0.4 m behind
        // the front and facing out of the room, a Blender -Y that the import leaves as -Z. Its other
        // cut pieces stand inside the room and carry no plane.
        [Test]
        public void TheMasonryKitsOuterWallPiecesCarryTheirBackFace()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Models/UndergroundKits/Masonry.fbx");
            Assert.That(model, Is.Not.Null);
            var pieces = model.GetComponentsInChildren<UndergroundKitPiece>(true);
            Assert.That(pieces.Where(piece => piece.Exterior).Select(piece => piece.name),
                Is.EquivalentTo(new[] { "StairUp", "Wall", "WallB" }));
            Assert.That(pieces.Where(piece => !piece.Exterior).Select(piece => piece.name),
                Is.EquivalentTo(new[] { "Arch", "Partition", "PartitionB", "Pillar", "Post" }));
            foreach (var piece in pieces.Where(piece => piece.Exterior))
            {
                Assert.That(Vector3.Distance(piece.OutsidePoint, new Vector3(0f, 0f, -0.4f)), Is.LessThan(0.0001f), piece.name);
                Assert.That(Vector3.Distance(piece.OutwardNormal, Vector3.back), Is.LessThan(0.0001f), piece.name);
            }
        }

        // The cave kit's Spout and Outlet, each in the three variants of its Wall, are lengths of
        // the outer wall with the collider of its Wall, and their mouths have the measures of
        // UndergroundRoomKit.Cave, which the room's layout and water use: the Spout's black from
        // its sill up, as wide as its mouth, and its lip reaching into the room, all of it in the
        // part the cut hides; the Outlet's black from below its foot up to the top of its mouth,
        // as wide as the mouth, with its foot and the black below the base's top in the base,
        // which stays when the wall is cut down, and no collider but the wall's. The masonry kit
        // has neither. cave_kit.py's Blender +Y is the piece's +Z, into the room.
        [Test]
        public void TheCaveKitsSpoutAndOutletHaveTheMeasuresOfItsProfile()
        {
            const float tolerance = 0.001f;
            var profile = UndergroundRoomKit.Cave;
            var kit = UndergroundRoomBuilder.LoadKit(profile.Name).transform;
            var wallCollider = PartBounds(kit.Find("Wall"), "Col_Box_Wall");
            var spouts = profile.WaterWallPieces(UndergroundRoomWaterWallKind.Spout).ToArray();
            var outlets = profile.WaterWallPieces(UndergroundRoomWaterWallKind.Outlet).ToArray();
            Assert.That(spouts, Is.EqualTo(new[] { "Spout", "SpoutB", "SpoutC" }));
            Assert.That(outlets, Is.EqualTo(new[] { "Outlet", "OutletB", "OutletC" }));
            foreach (var name in spouts.Concat(outlets))
            {
                var piece = kit.Find(name);
                Assert.That(piece, Is.Not.Null, "The Cave kit has no " + name + ".");
                var values = piece.GetComponent<UndergroundKitPiece>();
                Assert.That(values, Is.Not.Null, name);
                Assert.That(values.Exterior, Is.True, name);
                var collider = PartBounds(piece, "Col_Box_" + name);
                Assert.That(Vector3.Distance(collider.min, wallCollider.min), Is.LessThan(tolerance), name);
                Assert.That(Vector3.Distance(collider.max, wallCollider.max), Is.LessThan(tolerance), name);
            }

            foreach (var name in spouts)
            {
                var spout = kit.Find(name);
                var dark = PartBounds(spout, name + "_Dark");
                Assert.That(dark.size.x, Is.EqualTo(profile.Spout.Width).Within(tolerance), name);
                Assert.That(dark.min.y, Is.EqualTo(profile.Spout.Sill).Within(tolerance), name);
                Assert.That(PartBounds(spout, name + "_Lip").max.z, Is.EqualTo(profile.Spout.Reach).Within(tolerance), name);
                foreach (var part in new[] { name + "_Mouth", name + "_Lip", name + "_Dark" })
                {
                    Assert.That(Part(spout, part).IsChildOf(spout.Find(name + UndergroundKitModelImport.UpperSuffix)), Is.True, part);
                }
            }

            foreach (var name in outlets)
            {
                var outlet = kit.Find(name);
                var footDark = PartBounds(outlet, name + "_FootDark");
                var upperDark = PartBounds(outlet, name + "_Dark");
                Assert.That(footDark.size.x, Is.EqualTo(profile.Outlet.Width).Within(tolerance), name);
                Assert.That(upperDark.size.x, Is.EqualTo(profile.Outlet.Width).Within(tolerance), name);
                Assert.That(footDark.min.y, Is.EqualTo(-profile.Outlet.Below).Within(tolerance), name);
                Assert.That(footDark.max.y, Is.EqualTo(upperDark.min.y).Within(tolerance), name);
                Assert.That(upperDark.max.y, Is.EqualTo(profile.Outlet.Above).Within(tolerance), name);

                // The wall's collider is its only one: a box over the stones would stand through
                // the water's surface, which the bake takes for dry land.
                Assert.That(outlet.GetComponentsInChildren<Collider>(true), Has.Length.EqualTo(1), name);
                var outletBase = outlet.Find(name + UndergroundRoomBuilder.BaseSuffix);
                foreach (var part in new[] { name + "_Foot", name + "_FootDark" })
                {
                    Assert.That(Part(outlet, part).IsChildOf(outletBase), Is.True, part);
                }

                foreach (var part in new[] { name + "_Stones", name + "_Dark" })
                {
                    Assert.That(Part(outlet, part).IsChildOf(outlet.Find(name + UndergroundKitModelImport.UpperSuffix)), Is.True, part);
                }
            }

            var masonry = UndergroundRoomBuilder.LoadKit(UndergroundRoomKit.Masonry.Name).transform;
            Assert.That(masonry.Find("Spout"), Is.Null);
            Assert.That(masonry.Find("Outlet"), Is.Null);
        }

        private static Transform Part(Transform piece, string name)
        {
            var part = piece.GetComponentsInChildren<Transform>(true).SingleOrDefault(transform => transform.name == name);
            Assert.That(part, Is.Not.Null, piece.name + " has no " + name + ".");
            return part;
        }

        // The bounds of the part below the piece in the piece's own frame: of its box collider, or
        // of the vertices it draws.
        private static Bounds PartBounds(Transform piece, string name)
        {
            var part = Part(piece, name);
            var collider = part.GetComponent<BoxCollider>();
            var points = collider != null
                ? Enumerable.Range(0, 8).Select(corner => collider.center + Vector3.Scale(collider.size * 0.5f, new Vector3(
                    (corner & 1) == 0 ? -1f : 1f,
                    (corner & 2) == 0 ? -1f : 1f,
                    (corner & 4) == 0 ? -1f : 1f)))
                : part.GetComponent<MeshFilter>().sharedMesh.vertices.AsEnumerable();
            var inPiece = points.Select(point => piece.InverseTransformPoint(part.TransformPoint(point))).ToArray();
            var bounds = new Bounds(inPiece[0], Vector3.zero);
            foreach (var point in inPiece)
            {
                bounds.Encapsulate(point);
            }

            return bounds;
        }

        private static void AssertError(UndergroundKitPiece piece, string expected)
        {
            Assert.That(piece.TryValidate(out var error), Is.False);
            Assert.That(error, Is.EqualTo(expected));
        }
    }
}
