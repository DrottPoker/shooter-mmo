using System.Collections.Generic;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // OccludedSilhouetteRendererFeature on the project's renderer draws a dark silhouette of a
    // marked object where an unmarked one hides it, and nothing anywhere else. A camera renders a
    // stage of its own into a small texture: a white wall, and red spheres or a garment quad, all
    // unlit but the garment. See docs/UNITY_CLIENT_ARCHITECTURE.md, Occluded Character Silhouette.
    public sealed class OccludedSilhouetteRenderTests
    {
        // Tests that draw, which tools/Run-UnityTests.ps1 leaves out; see tests/README.md.
        private const string GraphicsCategory = "Graphics";

        private const int Size = 64;
        private const float Darkened = 0.2f;
        private const float Unchanged = 0.01f;

        private Scene scene;
        private Camera camera;
        private RenderTexture target;
        private Texture2D readback;
        private readonly List<Object> created = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            scene = EditorSceneManager.NewPreviewScene();
            var cameraObject = Add(new GameObject("SilhouetteCamera"));
            camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.scene = scene;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.fieldOfView = 40f;
            camera.transform.position = new Vector3(0f, 0f, -6f);
            camera.transform.LookAt(Vector3.zero);
            target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = target;
            readback = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        }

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
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(readback);
            EditorSceneManager.ClosePreviewScene(scene);
        }

        // (a) The wall darkens where it hides the marked sphere and nowhere else.
        [Test]
        [Category(GraphicsCategory)]
        public void AWallDarkensWhereItHidesAMarkedSphere()
        {
            Wall(-2f);
            var sphere = Sphere(0f, 1.5f);
            OccludedSilhouette.Mark(sphere.transform);

            var image = Render();

            var over = Pixel(image, Vector3.zero);
            var beside = Corner(image);
            Assert.That(beside.r, Is.GreaterThan(0.5f), "the wall shows white beside the sphere");
            Assert.That(over.r, Is.LessThan(beside.r - Darkened), "the wall over the sphere is not darkened");
        }

        // (b) A marked sphere in front of the wall draws as it does unmarked.
        [Test]
        [Category(GraphicsCategory)]
        public void AVisibleMarkedSphereDrawsAsAnUnmarkedOne()
        {
            Wall(2f);
            var sphere = Sphere(0f, 1.5f);
            var unmarked = Render();
            OccludedSilhouette.Mark(sphere.transform);

            AssertSame(Render(), unmarked, "the visible marked sphere");
        }

        // (c) A marked sphere behind a marked sphere darkens nothing: the character never darkens
        // itself, such as an arm behind its torso.
        [Test]
        [Category(GraphicsCategory)]
        public void AMarkedSphereBehindAnotherMarkedSphereDarkensNothing()
        {
            var front = Sphere(0f, 1.5f);
            var back = Sphere(2f, 1.5f);
            var unmarked = Render();
            OccludedSilhouette.Mark(front.transform);
            OccludedSilhouette.Mark(back.transform);

            AssertSame(Render(), unmarked, "the front sphere");
        }

        // (d) An unmarked sphere behind the wall leaves the wall as it is.
        [Test]
        [Category(GraphicsCategory)]
        public void AnUnmarkedSphereBehindTheWallLeavesTheWallAsItIs()
        {
            Wall(-2f);
            Sphere(0f, 1.5f);

            var image = Render();

            Assert.That(Difference(Pixel(image, Vector3.zero), Corner(image)), Is.LessThan(Unchanged));
        }

        // (e) The silhouette of an alpha-clipped garment has its holes: the wall darkens behind the
        // cloth and not behind the hole, as the garment itself draws.
        [Test]
        [Category(GraphicsCategory)]
        public void TheSilhouetteOfAGarmentLeavesItsHolesOpen()
        {
            Wall(-2f);
            var cloth = Add(GameObject.CreatePrimitive(PrimitiveType.Quad));
            SceneManager.MoveGameObjectToScene(cloth, scene);
            Object.DestroyImmediate(cloth.GetComponent<Collider>());
            cloth.transform.localScale = new Vector3(3f, 3f, 1f);
            var renderer = cloth.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = GarmentWithHole();
            OccludedSilhouette.Mark(cloth.transform);

            var image = Render();

            // The quad's left half, u below 0.5, is cloth and its right half the hole.
            var wall = Corner(image);
            var behindCloth = Pixel(image, new Vector3(-0.75f, 0f, 0f));
            var behindHole = Pixel(image, new Vector3(0.75f, 0f, 0f));
            Assert.That(behindCloth.r, Is.LessThan(wall.r - Darkened), "the wall behind the cloth is not darkened");
            Assert.That(Difference(behindHole, wall), Is.LessThan(Unchanged), "the wall behind the hole is darkened");
        }

        private Material GarmentWithHole()
        {
            var texture = Add(new Texture2D(4, 4, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp });
            var pixels = new Color32[16];
            for (var index = 0; index < pixels.Length; index++)
            {
                pixels[index] = index % 4 < 2 ? new Color32(200, 180, 150, 255) : new Color32(200, 180, 150, 0);
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            var material = Add(new Material(Shader.Find("Mmorpg/Garment")));
            ArtMaterialCreator.SetGarmentSurface(material);
            material.SetTexture("_BaseMap", texture);
            return material;
        }

        private void Wall(float z)
        {
            var wall = Add(GameObject.CreatePrimitive(PrimitiveType.Quad));
            SceneManager.MoveGameObjectToScene(wall, scene);
            Object.DestroyImmediate(wall.GetComponent<Collider>());
            wall.transform.position = new Vector3(0f, 0f, z);
            wall.transform.localScale = new Vector3(20f, 20f, 1f);
            wall.GetComponent<MeshRenderer>().sharedMaterial = Unlit(Color.white);
        }

        private GameObject Sphere(float z, float diameter)
        {
            var sphere = Add(GameObject.CreatePrimitive(PrimitiveType.Sphere));
            SceneManager.MoveGameObjectToScene(sphere, scene);
            Object.DestroyImmediate(sphere.GetComponent<Collider>());
            sphere.transform.position = new Vector3(0f, 0f, z);
            sphere.transform.localScale = Vector3.one * diameter;
            sphere.GetComponent<MeshRenderer>().sharedMaterial = Unlit(Color.red);
            return sphere;
        }

        private Material Unlit(Color color)
        {
            var material = Add(new Material(Shader.Find("Universal Render Pipeline/Unlit")));
            material.SetColor("_BaseColor", color);
            return material;
        }

        private T Add<T>(T item)
            where T : Object
        {
            created.Add(item);
            return item;
        }

        private Color[] Render()
        {
            camera.Render();
            var active = RenderTexture.active;
            RenderTexture.active = target;
            readback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            readback.Apply();
            RenderTexture.active = active;
            return readback.GetPixels();
        }

        private Color Pixel(Color[] image, Vector3 world)
        {
            var screen = camera.WorldToScreenPoint(world);
            var x = Mathf.Clamp(Mathf.FloorToInt(screen.x), 0, Size - 1);
            var y = Mathf.Clamp(Mathf.FloorToInt(screen.y), 0, Size - 1);
            return image[(y * Size) + x];
        }

        private static Color Corner(Color[] image)
        {
            return image[(2 * Size) + 2];
        }

        private static float Difference(Color a, Color b)
        {
            return Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));
        }

        private static void AssertSame(Color[] image, Color[] expected, string what)
        {
            var differing = 0;
            for (var index = 0; index < image.Length; index++)
            {
                if (Difference(image[index], expected[index]) >= Unchanged)
                {
                    differing++;
                }
            }

            Assert.That(differing, Is.EqualTo(0), what + ": pixels that differ from the render without the bit");
        }
    }
}
