using Mmorpg.Client.Gameplay;
using UnityEngine;

namespace Mmorpg.Client.WorldActors
{
    // Conceals the characters that stand on a storey the building cutaway hides: the other
    // players, the world actors, such as NPCs, Mobs, and resource nodes, and the corpses. A
    // concealed view draws nothing and takes no click, and CombatantViewLocator and the quest
    // markers give no view of it, but it stays active and keeps moving and animating; the local
    // player is never concealed. It walks the views every frame while something is hidden or
    // concealed, so a view made on a hidden storey never shows, and does nothing otherwise. The
    // walk allocates nothing: each collection is a dictionary's ValueCollection, whose enumerator
    // is a struct.
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(PresentationExecutionOrder.Concealment)]
    public sealed class CutawayConcealment : MonoBehaviour
    {
        private WorldCutaway cutaway;
        private WorldSceneContext sceneContext;
        private WorldActorPresentationController actorPresentation;
        private CorpsePresentationController corpsePresentation;

        // How many views the last walk concealed.
        public int ConcealedCount { get; private set; }

        // Called by the composition root before the component is activated. Any source may be
        // null; its views are then not walked.
        public void Initialize(
            WorldCutaway worldCutaway,
            WorldSceneContext worldSceneContext,
            WorldActorPresentationController worldActorPresentation,
            CorpsePresentationController worldCorpsePresentation)
        {
            cutaway = worldCutaway;
            sceneContext = worldSceneContext;
            actorPresentation = worldActorPresentation;
            corpsePresentation = worldCorpsePresentation;
        }

        private void LateUpdate()
        {
            Advance(Time.unscaledDeltaTime);
        }

        // Walks the views while something is hidden or concealed. The frame's time lets a
        // concealed view collect its renderers again, as RendererConcealment describes.
        public void Advance(float deltaTime)
        {
            if (cutaway == null || (!cutaway.HidesAnything && ConcealedCount == 0))
            {
                return;
            }

            var hides = cutaway.HidesAnything;
            var concealed = 0;
            if (sceneContext != null)
            {
                foreach (var view in sceneContext.RemotePlayers)
                {
                    if (view == null)
                    {
                        continue;
                    }

                    var conceal = hides && cutaway.Conceals(view.transform.position);
                    if (conceal || view.IsConcealed)
                    {
                        view.SetConcealed(conceal, deltaTime);
                    }

                    concealed += conceal ? 1 : 0;
                }
            }

            if (actorPresentation != null)
            {
                foreach (var view in actorPresentation.Views)
                {
                    if (view == null)
                    {
                        continue;
                    }

                    var conceal = hides && cutaway.Conceals(view.transform.position);
                    if (conceal || view.IsConcealed)
                    {
                        view.SetConcealed(conceal, deltaTime);
                    }

                    concealed += conceal ? 1 : 0;
                }
            }

            if (corpsePresentation != null)
            {
                foreach (var target in corpsePresentation.Targets)
                {
                    if (target == null)
                    {
                        continue;
                    }

                    var conceal = hides && cutaway.Conceals(target.transform.position);
                    if (conceal || target.IsConcealed)
                    {
                        target.SetConcealed(conceal, deltaTime);
                    }

                    concealed += conceal ? 1 : 0;
                }
            }

            ConcealedCount = concealed;
        }
    }
}
