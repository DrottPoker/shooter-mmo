using System;
using Mmorpg.Client.Core;
using Mmorpg.Client.Worlds;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Gameplay
{
    // One room per local player. Only the presented position chooses it, including on join,
    // correction and teleport. The inactive parent hides an in-flight clone until it is bound.
    public sealed class UndergroundRoomStream : IDisposable
    {
        public delegate bool StartLoad(string address, out IAssetLoad load, out string error);

        private const float TimeoutSeconds = 30f;
        private readonly Transform parent;
        private readonly Action<RoomCutaway> bind;
        private readonly Action<string> failed;
        private readonly StartLoad startLoad;
        private string address;
        private IAssetLoad load;
        private AsyncInstantiateOperation<GameObject> creating;
        private GameObject holder;
        private float elapsed;
        private bool bound;
        private bool stopped;

        public UndergroundRoomStream(Transform parent, Action<RoomCutaway> bind, Action<string> failed, StartLoad startLoad = null)
        {
            this.parent = parent;
            this.bind = bind ?? throw new ArgumentNullException(nameof(bind));
            this.failed = failed ?? throw new ArgumentNullException(nameof(failed));
            this.startLoad = startLoad ?? ClientAssets.TryStartLoad<GameObject>;
        }

        public bool IsReady => !stopped && (address == null || bound);

        public void Show(string requested, float deltaTime)
        {
            if (stopped)
            {
                return;
            }

            try
            {
                Advance(string.IsNullOrEmpty(requested) ? null : requested, deltaTime);
            }
            catch (Exception exception)
            {
                stopped = true;
                ReleaseRoom(true);
                failed("Could not load underground room '" + requested + "'. " + exception.Message);
            }
        }

        private void Advance(string requested, float deltaTime)
        {
            if (requested != address)
            {
                ReleaseRoom(true);
                address = requested;
                elapsed = 0f;
                if (address != null && !startLoad(address, out load, out var error))
                {
                    throw new InvalidOperationException(error);
                }
            }

            if (IsReady)
            {
                return;
            }

            elapsed += deltaTime;
            if (elapsed >= TimeoutSeconds)
            {
                throw new TimeoutException("Timed out while preparing the room.");
            }

            if (!load.IsDone)
            {
                return;
            }

            if (creating == null)
            {
                if (!(load.Result is GameObject prefab))
                {
                    throw new InvalidOperationException(load.Error);
                }

                holder = new GameObject("UndergroundRoom");
                holder.SetActive(false);
                holder.transform.SetParent(parent, false);
                creating = Object.InstantiateAsync(prefab, holder.transform, prefab.transform.position, prefab.transform.rotation);
            }

            if (!creating.isDone)
            {
                return;
            }

            var clone = creating.Result[0];
            creating = null;
            if (!clone.TryGetComponent<RoomCutaway>(out var room))
            {
                throw new InvalidOperationException("The prefab has no room cutaway.");
            }

            if (!room.TryValidate(out var problem))
            {
                throw new InvalidOperationException(problem);
            }

            holder.SetActive(true);
            bound = true;
            bind(room);
        }

        private void ReleaseRoom(bool detach)
        {
            if (bound && detach)
            {
                bind(null);
            }

            bound = false;
            address = null;
            if (holder != null)
            {
                holder.SetActive(false);
            }

            if (creating != null && !creating.isDone)
            {
                // A superseded clone must never bind to the next place. Keep its asset alive
                // until Unity finishes the operation and discard the whole inactive hierarchy.
                var oldParent = holder;
                var oldLoad = load;
                var operation = creating;
                operation.completed += _ =>
                {
                    // A scene change can destroy the parent before Unity integrates the clone.
                    if (oldParent == null && operation.Result != null)
                    {
                        foreach (var orphan in operation.Result)
                        {
                            if (orphan != null)
                            {
                                orphan.SetActive(false);
                                Object.Destroy(orphan);
                            }
                        }
                    }

                    Discard(oldParent, oldLoad);
                };
            }
            else
            {
                Discard(holder, load);
            }

            creating = null;
            holder = null;
            load = null;
        }

        private static void Discard(GameObject root, IAssetLoad asset)
        {
            if (root != null)
            {
                Object.Destroy(root);
            }

            asset?.Release();
        }

        public void Dispose()
        {
            stopped = true;
            ReleaseRoom(false);
        }
    }
}
