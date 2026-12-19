using Mmorpg.Client.Gameplay;
using UnityEngine;

namespace Mmorpg.Client.WorldActors
{
    // One bounded list for the entire view. A short trailing segment lets bent grass spring back.
    [DisallowMultipleComponent, DefaultExecutionOrder(PresentationExecutionOrder.GroundMarkers)]
    public sealed class VegetationPresentation : MonoBehaviour
    {
        private const int Capacity = 8;
        private static readonly int Count = Shader.PropertyToID("_VegetationCount");
        private static readonly int Feet = Shader.PropertyToID("_VegetationFeet");
        private static readonly int Trails = Shader.PropertyToID("_VegetationTrails");

        private readonly Transform[] nearest = new Transform[Capacity];
        private readonly float[] distances = new float[Capacity];
        private readonly Vector4[] feet = new Vector4[Capacity];
        private readonly Vector4[] trails = new Vector4[Capacity];
        private readonly Transform[] previous = new Transform[Capacity];
        private readonly Vector3[] tails = new Vector3[Capacity];
        private WorldSceneContext world;
        private WorldActorPresentationController actors;
        private int count;

        public void Initialize(WorldSceneContext scene, WorldActorPresentationController presentation)
        {
            world = scene;
            actors = presentation;
        }

        private void LateUpdate()
        {
            var local = world != null ? world.LocalPlayer : null;
            if (local == null)
            {
                Clear();
                return;
            }

            var origin = local.transform.position;
            count = 0;
            Consider(local.transform, origin);
            foreach (var remote in world.RemotePlayers)
            {
                if (remote != null && !remote.IsConcealed && remote.isActiveAndEnabled)
                {
                    Consider(remote.transform, origin);
                }
            }

            if (actors != null)
            {
                foreach (var view in actors.Views)
                {
                    if (view is MobView mob && mob.IsTargetActive && !mob.IsConcealed && mob.isActiveAndEnabled)
                    {
                        Consider(mob.transform, origin);
                    }
                }
            }

            Publish(Time.deltaTime);
        }

        internal void Consider(Transform body, Vector3 origin)
        {
            var distance = (body.position - origin).sqrMagnitude;
            if (distance > 25f * 25f || (count == Capacity && distance >= distances[Capacity - 1]))
            {
                return;
            }

            var index = Mathf.Min(count, Capacity - 1);
            while (index > 0 && distances[index - 1] > distance)
            {
                nearest[index] = nearest[index - 1];
                distances[index] = distances[index - 1];
                index--;
            }

            nearest[index] = body;
            distances[index] = distance;
            count = Mathf.Min(count + 1, Capacity);
        }

        internal void Publish(float elapsed)
        {
            var recovery = 1f - Mathf.Exp(-6f * elapsed);
            for (var i = 0; i < count; i++)
            {
                var point = nearest[i].position;
                var tail = point;
                for (var j = 0; j < Capacity; j++)
                {
                    if (nearest[i] == previous[j] && (point - tails[j]).sqrMagnitude < 9f)
                    {
                        tail = Vector3.Lerp(tails[j], point, recovery);
                        break;
                    }
                }

                feet[i] = point;
                trails[i] = tail;
            }

            for (var i = 0; i < Capacity; i++)
            {
                previous[i] = i < count ? nearest[i] : null;
                tails[i] = trails[i];
            }

            Shader.SetGlobalInteger(Count, count);
            Shader.SetGlobalVectorArray(Feet, feet);
            Shader.SetGlobalVectorArray(Trails, trails);
            count = 0;
        }

        private void OnDisable()
        {
            Clear();
        }

        private void Clear()
        {
            count = 0;
            System.Array.Clear(previous, 0, Capacity);
            Shader.SetGlobalInteger(Count, 0);
        }
    }
}
