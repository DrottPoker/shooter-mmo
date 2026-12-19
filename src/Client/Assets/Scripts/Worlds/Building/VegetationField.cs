using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Worlds
{
    // One mesh per visible patch, including in Scene view.
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class VegetationField : MonoBehaviour
    {
        [SerializeField, HideInInspector] private Material material;
        private readonly Dictionary<Vector2Int, VegetationPatch> patches = new Dictionary<Vector2Int, VegetationPatch>();
        private sealed class Cached
        {
            public Mesh Mesh;
            public float LastSeen;
        }

        private readonly Dictionary<VegetationPatch, Cached> meshes = new Dictionary<VegetationPatch, Cached>();
        private readonly List<VegetationPatch> expired = new List<VegetationPatch>();
        private readonly Plane[] planes = new Plane[6];
        private bool indexed;

        public Material Material { get => material; set => material = value; }

        public static Vector2Int Tile(Vector3 point)
        {
            return new Vector2Int(Mathf.FloorToInt(point.x / VegetationPatch.Size),
                Mathf.FloorToInt(point.z / VegetationPatch.Size));
        }

        private void OnEnable()
        {
            indexed = false;
            RenderPipelineManager.beginCameraRendering += Draw;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= Draw;
            foreach (var mesh in meshes.Values)
            {
                Release(mesh.Mesh);
            }

            meshes.Clear();
            patches.Clear();
        }

        private static void Release(Mesh mesh)
        {
            if (Application.isPlaying)
            {
                Destroy(mesh);
            }
            else
            {
                DestroyImmediate(mesh);
            }
        }

        private void OnTransformChildrenChanged()
        {
            indexed = false;
        }

        private void Index()
        {
            patches.Clear();
            foreach (Transform child in transform)
            {
                if (child.TryGetComponent<VegetationPatch>(out var patch))
                {
                    patches[patch.Tile] = patch;
                }
            }

            indexed = true;
        }

        private void Draw(ScriptableRenderContext context, Camera camera)
        {
            if (material == null || (camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView)
                || (camera.cullingMask & (1 << gameObject.layer)) == 0)
            {
                return;
            }

            if (!indexed)
            {
                Index();
            }

            var eye = camera.transform.position;
            var now = Time.realtimeSinceStartup;
            var center = Tile(eye);
            // Keep a margin around the 40 m fade to avoid rebuilding as the camera turns.
            const int radius = 6;
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            for (var z = center.y - radius; z <= center.y + radius; z++)
            {
                for (var x = center.x - radius; x <= center.x + radius; x++)
                {
                    if (!patches.TryGetValue(new Vector2Int(x, z), out var patch)
                        || patch == null || !patch.isActiveAndEnabled || patch.Plants.Length == 0)
                    {
                        continue;
                    }

                    if (patch.Dirty && meshes.Remove(patch, out var previous))
                    {
                        Release(previous.Mesh);
                    }

                    var bounds = patch.Bounds;
                    if (bounds.SqrDistance(eye) > 40f * 40f || !GeometryUtility.TestPlanesAABB(planes, bounds))
                    {
                        continue;
                    }

                    if (!meshes.TryGetValue(patch, out var cached))
                    {
                        cached = new Cached { Mesh = VegetationMesh.Build(patch.Plants) };
                        meshes.Add(patch, cached);
                    }

                    cached.LastSeen = now;
                    var parameters = new RenderParams(material)
                    {
                        camera = camera,
                        worldBounds = bounds,
                        layer = gameObject.layer,
                        shadowCastingMode = bounds.SqrDistance(eye) < 22f * 22f ? ShadowCastingMode.On : ShadowCastingMode.Off,
                        receiveShadows = true
                    };
                    Graphics.RenderMesh(parameters, cached.Mesh, 0, Matrix4x4.identity);
                }
            }

            foreach (var pair in meshes)
            {
                if (pair.Key == null || !pair.Key.isActiveAndEnabled || pair.Key.Plants.Length == 0
                    || now - pair.Value.LastSeen > 5f)
                {
                    expired.Add(pair.Key);
                }
            }

            foreach (var patch in expired)
            {
                Release(meshes[patch].Mesh);
                meshes.Remove(patch);
            }

            expired.Clear();
        }
    }
}
