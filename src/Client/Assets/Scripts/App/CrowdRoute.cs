#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mmorpg.Client.Api;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Ui;
using Mmorpg.Client.WorldActors;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.App
{
    public sealed partial class CrowdBenchmarkRunner
    {
        private readonly List<CrowdFrames.Window> windows = new List<CrowdFrames.Window>();
        // The live steps, without entering the World again and the replays.
        private CrowdFrames played;
        private WorldActorPresentationController actors;
        private InventoryClientController inventory;
        private InventoryWindows ui;
        private CombatClientController combat;
        private CombatHud hud;
        private TargetRingPresentation ring;

        public void SetWorld(WorldSceneContext context, WorldActorPresentationController presentation,
            InventoryClientController items, InventoryWindows inventoryWindows, CombatClientController fight,
            CombatHud combatHud, TargetRingPresentation targetRing,
            AbilityClientController abilities, CorpseClientController corpses)
        {
            world = context;
            actors = presentation;
            inventory = items;
            ui = inventoryWindows;
            combat = fight;
            hud = combatHud;
            ring = targetRing;
            skills = abilities;
            loot = corpses;
        }

        private bool Ready(int count)
        {
            return world != null && world.LocalPlayer != null && world.LocalPlayer.IsServerAuthoritative
                && world.IsWorldShown && Shown(world) == count;
        }

        private int ShownMobs() => actors == null ? 0 : actors.Views.Count(view => view is MobView mob && mob.Creature != null);

        private IEnumerator Until(Func<bool> ready, string step, int seconds = 30, CrowdFrames frames = null)
        {
            var end = Time.realtimeSinceStartup + seconds;
            while (!ready())
            {
                Require(!failed && Time.realtimeSinceStartup < end, step + " timed out.");
                yield return null;
                frames?.Sample();
            }
        }

        private void Picture(string path)
        {
#if UNITY_EDITOR
            // Batch Play Mode has no Game view back buffer. Render the player's current view.
            var camera = world.LocalPlayer.PlayerCamera.Camera;
            var previous = camera.targetTexture;
            var active = RenderTexture.active;
            var target = RenderTexture.GetTemporary(960, 540, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            var async = UnityEditor.ShaderUtil.allowAsyncCompilation;
            try
            {
                UnityEditor.ShaderUtil.allowAsyncCompilation = false;
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
                File.WriteAllBytes(path + ".png", image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previous;
                RenderTexture.active = active;
                UnityEditor.ShaderUtil.allowAsyncCompilation = async;
                RenderTexture.ReleaseTemporary(target);
                Destroy(image);
            }
#else
            if (Environment.GetEnvironmentVariable("MMORPG_CROWD_ROUTE") == "check")
            {
                ScreenCapture.CaptureScreenshot(path + ".png");
            }
#endif
        }

        private IEnumerator Town(string path, CrowdResult result)
        {
            Picture(path + "-crowd");
            inventory.EnsureFullState();
            yield return Until(() => inventory.State.CanMutate, "Loading inventory");
            // The frame that closed the standing recording is not part of the route.
            yield return null;
            played = new CrowdFrames();
            var gear = new CrowdFrames(played);
            ui.SetInventoryOpen(true);
            ui.SetEquipmentOpen(true);
            var slot = inventory.State.ConfirmedSnapshot.PermanentInventory.Slots
                .First(s => s.Item != null && s.Item.DefinitionId == "weapon.iron_sword");
            Require(inventory.TryEquip(slot.Item, "main_hand", out var error), error);
            yield return Until(() => !inventory.State.HasPendingOperations &&
                inventory.State.ConfirmedSnapshot.Equipment.Any(s => s.Item?.ItemInstanceId == slot.Item.ItemInstanceId),
                "Equipping sword", frames: gear);
            Require(ui.IsEquipmentOpen && ui.IsInventoryOpen, "Inventory did not open.");
            for (var i = 0; i < 30; i++)
            {
                yield return null;
                gear.Sample();
            }
            Picture(path + "-inventory");
            yield return null;
            ui.SetInventoryOpen(false);
            ui.SetEquipmentOpen(false);
            windows.Add(gear.End("inventory"));
            yield return Walk(new Vector3(0, 0, -44), "exploration");
            Picture(path + "-gate");
            yield return Walk(new Vector3(0, 0, -18), "town-entry");

            var turns = new CrowdFrames(played);
            var camera = world.LocalPlayer.PlayerCamera;
            for (var i = 0; i < 4; i++)
            {
                camera.RotateYaw(160);
                for (var frame = 0; frame < 10; frame++)
                {
                    yield return null;
                    turns.Sample();
                }
            }
            windows.Add(turns.End("fast-turns"));
            Require(Shown(world) == result.expectedBots, "Town population changed.");
            // Leave and come back as a player does. A new session also starts the movement inputs over.
            var session = client.Session;
            var (character, shard) = (session.SelectedCharacter, session.SelectedShard);
            yield return Depart();
            ClientSceneLoader.LoadCharacterSelect();
            yield return new WaitForSecondsRealtime(2f);
            session.Select(character, shard);
            var start = Time.realtimeSinceStartup;
            using (var api = new ApiClient(15))
            {
                yield return Enter(api, character, shard, result.scene);
            }
            yield return Until(() => Ready(result.expectedBots), "Entering the World again", 90);
            result.worldReloadSeconds = Time.realtimeSinceStartup - start;
            Picture(path + "-reloaded");
            // The next step starts after the frame that finished the crowd.
            yield return null;
        }

        private IEnumerator Walk(Vector3 target, string phase)
        {
            var player = world.LocalPlayer;
            var direction = target - player.transform.position;
            var camera = player.PlayerCamera;
            camera.RotateYaw(Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg - camera.Yaw);
            var motion = new CrowdFrames(played);
            player.MoveTo(target);
            var start = Time.realtimeSinceStartup;
            var previous = 0f;
            while (!player.TryGetAuthoritativePosition(out var position) || Horizontal(position, target) > 0.8f)
            {
                var elapsed = Time.realtimeSinceStartup - start;
                Require(hub.Session.IsJoined && elapsed < 60, "Could not finish " + phase + ".");
                var offset = 32f * Mathf.Sin(elapsed * 1.6f);
                camera.RotateYaw(offset - previous);
                previous = offset;
                yield return null;
                motion.Sample();
            }
            camera.RotateYaw(-previous);
            windows.Add(motion.End(phase));
        }

        private static float Horizontal(Vector3 a, Vector3 b) =>
            Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));

        private IEnumerator Combat(string path, CrowdResult result)
        {
            yield return Walk(new Vector3(0, 0, -44), "combat-approach");
            var player = world.LocalPlayer;
            var camera = player.PlayerCamera;
            var wolf = actors.Views.OfType<MobView>().Where(m => m.ActorDefinitionId == "mob.grey_wolf")
                .OrderBy(m => Horizontal(m.TargetPosition, player.transform.position)).First();
            var deadline = Time.realtimeSinceStartup + 20;
            while (Horizontal(wolf.TargetPosition, player.transform.position) > 1.7f)
            {
                Require(Time.realtimeSinceStartup < deadline, "Mob stayed out of reach.");
                player.Approach(wolf.TargetPosition, 1f);
                yield return new WaitForSecondsRealtime(0.35f);
            }
            player.StopMoving();
            yield return new WaitForSecondsRealtime(0.5f);
            var look = wolf.TargetPosition - player.transform.position;
            var yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
            camera.RotateYaw(yaw - camera.Yaw);
            var traceFile = path + "-combat.v1.bin";
            result.effects = new int[3];
            result.shownPlayers = new int[3];
            result.shownMobs = new int[3];
            result.replayVersion = CrowdReplay.Version;
            var initial = Presented(actors);
            string final = null;
            for (var pass = 0; pass < 3; pass++)
            {
                var live = pass == 0;
                CrowdReplay trace = null;
                if (live)
                {
                    trace = new CrowdReplay();
                    world.SeedPresentation(trace);
                    actors.SeedPresentation(trace);
                    combat.SeedPresentation(trace);
                    hub.StartPresentationCapture(trace);
                    // Building the seed is work of the benchmark, so it stays out of the frames.
                    yield return null;
                }
                else
                {
                    trace = CrowdReplay.Read(traceFile);
                    result.packets = trace.Count;
                    hub.ClearPresentation();
                    combat.State.Clear();
                    yield return null;
                    hub.SeedPresentation(trace);
                    // The same work as entering the World, which other programs can slow down.
                    yield return Until(() => Presented(actors) == initial, "Replay initial population", 90);
                    yield return new WaitForSecondsRealtime(1.2f);
                }
                var before = hud.BenchmarkEffects;
                camera.RotateYaw(yaw - camera.Yaw);
                var phase = new CrowdFrames(live ? played : null);
                if (live)
                {
                    Require(combat.TryAttackTarget(wolf.TargetEntityId, out _, out var error), error);
                }
                else
                {
                    hub.StartPresentationReplay(trace);
                }

                var start = Time.realtimeSinceStartup;
                var pictured = false;
                do
                {
                    yield return null;
                    phase.Sample();
                    var elapsed = Time.realtimeSinceStartup - start;
                    Require(elapsed < 15 && hub.Session.IsJoined && !failed, "Combat sequence interrupted.");
                    camera.RotateYaw(yaw + 15f * Mathf.Sin(elapsed * 1.2f) - camera.Yaw);
                    if (!pictured && ring.IsVisible && hud.BenchmarkEffects > before)
                    {
                        Picture(path + "-combat-" + pass);
                        pictured = true;
                    }
                }
                while (live ? Time.realtimeSinceStartup - start < 6 : !hub.PresentationComplete);

                if (live)
                {
                    hub.FinishPresentationCapture(traceFile);
                    windows.Add(played.End("route"));
                }
                windows.Add(phase.End(live ? "combat-live" : "combat-replay-" + pass));
                result.effects[pass] = hud.BenchmarkEffects - before;
                Require(pictured, "Target ring or hit effect missing in pass " + pass + ".");
                result.shownPlayers[pass] = Shown(world);
                result.shownMobs[pass] = ShownMobs();
                Require(result.effects[pass] > 0 && result.effects[pass] == result.effects[0], "Missing combat effects.");
                Require(result.shownPlayers[pass] == result.expectedBots && result.shownMobs[pass] > 0,
                    "Missing players or Mobs.");
                var presented = Presented(actors);
                if (live)
                {
                    final = presented;
                }
                Require(final == presented, "Replay actor identities changed.");
            }
        }

        private string Presented(WorldActorPresentationController actors)
        {
            var players = world.RemotePlayers.Where(view => view != null && view.Body != null)
                .Select(view => view.NetworkEntityId).OrderBy(id => id);
            var mobs = actors.Views.OfType<MobView>().Where(m => m != null && m.Creature != null)
                .Select(m => m.TargetEntityId).OrderBy(id => id);
            return string.Join(",", players) + "/" + string.Join(",", mobs);
        }
    }
}
#endif
