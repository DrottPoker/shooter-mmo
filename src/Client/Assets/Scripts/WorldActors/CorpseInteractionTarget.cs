using System;
using System.Collections.Generic;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.GameProtocol;
using UnityEngine;

namespace Mmorpg.Client.WorldActors
{
    [DisallowMultipleComponent]
    public sealed class CorpseInteractionTarget : MonoBehaviour, IWorldInteractionTarget
    {
        private readonly RendererConcealment concealment = new RendererConcealment();
        private readonly List<Collider> colliders = new List<Collider>();

        // The colliders that concealment switched off and reveal switches on again.
        private readonly List<Collider> switchedOff = new List<Collider>();

        public RealtimeWorldInteractionTargetKind TargetKind
        {
            get { return RealtimeWorldInteractionTargetKind.Corpse; }
        }

        public ulong TargetEntityId
        {
            get { return 0; }
        }

        public Guid TargetRuntimeId { get; private set; }

        public long TargetRevision
        {
            get { return 1; }
        }

        public bool IsTargetActive { get; private set; }

        public string TargetDisplayName { get; private set; } = string.Empty;

        // Whether the local player may loot the corpse; the world menu offers Loot only then.
        public bool IsLootable { get; private set; } = true;

        public Vector3 TargetPosition
        {
            get { return transform.position; }
        }

        // Whether the building cutaway conceals the corpse, which lies on a hidden storey: nothing
        // of it draws and the pointer cannot pick it.
        public bool IsConcealed
        {
            get { return concealment.IsConcealed; }
        }

        // Called again while concealed, with the time since the last call, it also conceals the
        // renderers and colliders that arrived since, whenever it collects the renderers again.
        public void SetConcealed(bool concealed, float deltaTime = 0f)
        {
            if (!concealment.Apply(transform, concealed, deltaTime))
            {
                return;
            }

            if (concealed)
            {
                GetComponentsInChildren(true, colliders);
                foreach (var collider in colliders)
                {
                    if (collider.enabled)
                    {
                        collider.enabled = false;
                        if (!switchedOff.Contains(collider))
                        {
                            switchedOff.Add(collider);
                        }
                    }
                }

                return;
            }

            foreach (var collider in switchedOff)
            {
                if (collider != null)
                {
                    collider.enabled = true;
                }
            }

            switchedOff.Clear();
            colliders.Clear();
        }

        public void Apply(CorpsePresenceEntry corpse)
        {
            if (corpse == null)
            {
                throw new ArgumentNullException(nameof(corpse));
            }

            TargetRuntimeId = corpse.CorpseId;
            TargetDisplayName = corpse.SourceDisplayName;
            IsLootable = corpse.IsLootable;
            IsTargetActive = true;
        }
    }
}
