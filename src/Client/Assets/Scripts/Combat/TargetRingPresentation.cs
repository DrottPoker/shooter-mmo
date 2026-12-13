using Mmorpg.Client.Gameplay;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Combat
{
    // Replaceable presentation: a flat ring on the ground under the selected target, red for a
    // hostile and green for a target the character cannot attack. It follows the target's view
    // every frame, sized from its bounds, and hides without a target or while the target's view
    // is hidden. Presentation only; it has no collider, so it never takes a click or stops the
    // camera.
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(PresentationExecutionOrder.GroundMarkers)]
    public sealed class TargetRingPresentation : MonoBehaviour
    {
        public const string RingName = "TargetRing";

        // The smallest ring, so a small target still shows one that reads from the camera.
        public const float MinimumRadius = 0.5f;

        // How far the ring stands outside the target's bounds, and how wide it is.
        public const float Margin = 0.15f;
        public const float BandWidth = 0.12f;

        // Above the ground point, so the ring never fights the ground for the same depth.
        public const float GroundOffset = 0.04f;

        private const int Segments = 48;

        private CombatTargetingController targeting;
        private CombatantViewLocator views;
        private Material baseMaterial;
        private Color hostileColor = Color.red;
        private Color friendlyColor = Color.green;
        private GameObject ring;
        private Mesh mesh;
        private Material material;
        private Vector3[] vertices;
        private float builtRadius = -1f;
        private int shownRelation = -1;

        // Whether the ring shows now.
        public bool IsVisible
        {
            get { return ring != null && ring.activeSelf; }
        }

        // The outer radius of the shown ring.
        public float Radius
        {
            get { return builtRadius; }
        }

        // The color of the shown ring.
        public Color ShownColor
        {
            get { return shownRelation == 1 ? hostileColor : friendlyColor; }
        }

        // Called by the composition root before the component is activated. The material is a
        // transparent unlit one; the ring takes its own copy and colors it.
        public void Initialize(
            CombatTargetingController combatTargeting,
            CombatantViewLocator combatantViews,
            Material ringMaterial,
            Color hostile,
            Color friendly)
        {
            targeting = combatTargeting;
            views = combatantViews;
            baseMaterial = ringMaterial;
            hostileColor = hostile;
            friendlyColor = friendly;
        }

        // The outer radius of the ring around a target whose bounds reach this far.
        public static float RingRadius(float targetRadius)
        {
            return Mathf.Max(MinimumRadius, targetRadius + Margin);
        }

        private void LateUpdate()
        {
            var targetId = targeting != null ? targeting.TargetEntityId : 0;
            if (targetId == 0 || views == null || !views.TryGetView(targetId, out var view))
            {
                SetVisible(false);
                return;
            }

            EnsureRing();
            var radius = RingRadius(view.Radius);
            if (radius != builtRadius)
            {
                BuildMesh(radius);
            }

            var relation = targeting.IsHostile(targetId) ? 1 : 0;
            if (relation != shownRelation)
            {
                shownRelation = relation;
                SetColor(relation == 1 ? hostileColor : friendlyColor);
            }

            ring.transform.SetPositionAndRotation(
                view.Position + (Vector3.up * GroundOffset),
                Quaternion.identity);
            SetVisible(true);
        }

        private void OnDestroy()
        {
            if (ring != null)
            {
                Destroy(ring);
            }

            if (mesh != null)
            {
                Destroy(mesh);
            }

            if (material != null)
            {
                Destroy(material);
            }
        }

        private void EnsureRing()
        {
            if (ring != null)
            {
                return;
            }

            ring = new GameObject(RingName);
            ring.transform.SetParent(transform, false);
            mesh = new Mesh { name = RingName };
            mesh.MarkDynamic();
            vertices = new Vector3[Segments * 2];
            var normals = new Vector3[vertices.Length];
            var colors = new Color32[vertices.Length];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[Segments * 6];
            for (var segment = 0; segment < Segments; segment++)
            {
                var inner = segment * 2;
                var next = ((segment + 1) % Segments) * 2;
                normals[inner] = Vector3.up;
                normals[inner + 1] = Vector3.up;
                colors[inner] = new Color32(255, 255, 255, 255);
                colors[inner + 1] = new Color32(255, 255, 255, 255);
                uvs[inner] = new Vector2((float)segment / Segments, 0f);
                uvs[inner + 1] = new Vector2((float)segment / Segments, 1f);

                // Clockwise seen from above, so the ring faces up.
                var triangle = segment * 6;
                triangles[triangle] = inner;
                triangles[triangle + 1] = next + 1;
                triangles[triangle + 2] = inner + 1;
                triangles[triangle + 3] = inner;
                triangles[triangle + 4] = next;
                triangles[triangle + 5] = next + 1;
            }

            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.colors32 = colors;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            ring.AddComponent<MeshFilter>().sharedMesh = mesh;

            var meshRenderer = ring.AddComponent<MeshRenderer>();
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            meshRenderer.lightProbeUsage = LightProbeUsage.Off;
            meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            if (baseMaterial != null)
            {
                material = new Material(baseMaterial) { name = RingName };

                // A flat color: the ring's color and alpha come from the base color alone.
                if (material.HasProperty("_BaseMap"))
                {
                    material.SetTexture("_BaseMap", Texture2D.whiteTexture);
                }

                if (material.HasProperty("_MainTex"))
                {
                    material.SetTexture("_MainTex", Texture2D.whiteTexture);
                }

                // Both sides draw, so the ring shows from any camera angle.
                if (material.HasProperty("_Cull"))
                {
                    material.SetFloat("_Cull", (float)CullMode.Off);
                }

                meshRenderer.sharedMaterial = material;
            }

            ring.SetActive(false);
        }

        private void BuildMesh(float radius)
        {
            builtRadius = radius;
            var innerRadius = Mathf.Max(0f, radius - BandWidth);
            for (var segment = 0; segment < Segments; segment++)
            {
                var angle = segment * (2f * Mathf.PI / Segments);
                var direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                vertices[segment * 2] = direction * innerRadius;
                vertices[(segment * 2) + 1] = direction * radius;
            }

            mesh.vertices = vertices;
            mesh.RecalculateBounds();
        }

        private void SetColor(Color color)
        {
            if (material == null)
            {
                return;
            }

            material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", color);
            }
        }

        private void SetVisible(bool visible)
        {
            if (ring != null && ring.activeSelf != visible)
            {
                ring.SetActive(visible);
            }
        }
    }
}
