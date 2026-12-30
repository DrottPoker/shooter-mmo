using System;
using Mmorpg.Client.Core;
using Mmorpg.Client.Worlds;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Gameplay
{
    // Holds the room the local player stands in and the one behind the nearest opening, which
    // waits inactive so that walking through it has nothing left to load. Only the presented
    // position chooses the shown room, including on join, correction and teleport.
    public sealed class UndergroundRoomStream : IDisposable
    {
        public delegate bool StartLoad(string address, out IAssetLoad load, out string error);

        private const float TimeoutSeconds = 30f;
        private readonly Transform parent;
        private readonly Action<RoomCutaway> bind;
        private readonly Action<string> failed;
        private readonly StartLoad startLoad;
        private Room shown;
        private Room ahead;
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

        public bool IsReady => !stopped && (shown == null || bound);

        // The room that waits behind an opening, or null.
        public string Ahead => ahead?.Address;

        public void Show(string requested, string next, float deltaTime)
        {
            if (stopped)
            {
                return;
            }

            Choose(string.IsNullOrEmpty(requested) ? null : requested, string.IsNullOrEmpty(next) ? null : next);
            try
            {
                Present(deltaTime);
            }
            catch (Exception exception)
            {
                Hide();
                Dispose();
                failed("Could not load underground room '" + requested + "'. " + exception.Message);
                return;
            }

            // The room the player stands in comes first.
            if (IsReady)
            {
                Prepare();
            }
        }

        // Going through an opening swaps the two: the room left behind is then the nearest one.
        private void Choose(string requested, string next)
        {
            var first = shown;
            var second = ahead;
            if (requested != first?.Address)
            {
                Hide();
                elapsed = 0f;
            }

            shown = Pick(requested, first, second);
            ahead = next == requested ? null : Pick(next, first, second);
            ReleaseUnlessHeld(first);
            ReleaseUnlessHeld(second);
        }

        private static Room Pick(string address, Room first, Room second)
        {
            return address == null ? null
                : first?.Address == address ? first
                : second?.Address == address ? second
                : new Room(address);
        }

        private void ReleaseUnlessHeld(Room room)
        {
            if (room != null && room != shown && room != ahead)
            {
                room.Release();
            }
        }

        private void Present(float deltaTime)
        {
            if (IsReady)
            {
                return;
            }

            elapsed += deltaTime;
            if (elapsed >= TimeoutSeconds)
            {
                throw new TimeoutException("Timed out while preparing the room.");
            }

            if (shown.Advance(parent, startLoad))
            {
                bound = true;
                bind(shown.Open());
            }
        }

        // A room that cannot be prepared is no fault yet: walking into it tries again.
        private void Prepare()
        {
            if (ahead == null || ahead.IsBroken)
            {
                return;
            }

            try
            {
                ahead.Advance(parent, startLoad);
            }
            catch (Exception exception)
            {
                ahead.Break();
                ClientLog.Warning(ClientLogCategory.Client,
                    "Could not prepare underground room '" + ahead.Address + "'. " + exception.Message);
            }
        }

        private void Hide()
        {
            if (bound)
            {
                bound = false;
                bind(null);
            }

            shown?.Close();
        }

        public void Dispose()
        {
            stopped = true;
            shown?.Release();
            ahead?.Release();
            shown = null;
            ahead = null;
        }

        // One room's load and its clone, which stays below an inactive parent until it is opened.
        private sealed class Room
        {
            private IAssetLoad load;
            private AsyncInstantiateOperation<GameObject> creating;
            private GameObject holder;
            private RoomCutaway view;

            public Room(string address)
            {
                Address = address;
            }

            public string Address { get; }

            // Set when the room could not be prepared. Only standing in it tries again.
            public bool IsBroken { get; private set; }

            // Takes the next step and returns whether the room can be opened.
            public bool Advance(Transform parent, StartLoad startLoad)
            {
                if (view != null)
                {
                    return true;
                }

                IsBroken = false;
                if (load == null && !startLoad(Address, out load, out var error))
                {
                    throw new InvalidOperationException(error);
                }

                if (!load.IsDone)
                {
                    return false;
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
                    return false;
                }

                if (!creating.Result[0].TryGetComponent<RoomCutaway>(out var room))
                {
                    throw new InvalidOperationException("The prefab has no room cutaway.");
                }

                if (!room.TryValidate(out var problem))
                {
                    throw new InvalidOperationException(problem);
                }

                view = room;
                return true;
            }

            public RoomCutaway Open()
            {
                holder.SetActive(true);
                return view;
            }

            public void Close()
            {
                if (holder != null)
                {
                    holder.SetActive(false);
                }
            }

            public void Break()
            {
                Release();
                IsBroken = true;
            }

            public void Release()
            {
                Close();
                if (creating != null && !creating.isDone)
                {
                    // Keep the asset alive until Unity finishes the clone, then discard both.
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
                view = null;
            }

            private static void Discard(GameObject root, IAssetLoad asset)
            {
                if (root != null)
                {
                    Object.Destroy(root);
                }

                asset?.Release();
            }
        }
    }
}
