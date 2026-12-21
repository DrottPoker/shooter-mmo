#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Mmorpg.Client.Api;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.WorldActors;
using Mmorpg.Client.Worlds;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Mmorpg.Client.App
{
    public sealed partial class CrowdBenchmarkRunner
    {
        private AbilityClientController skills;
        private CorpseClientController loot;
        private BenchmarkProbe probe;
        private CrowdFrames integratedFrames;

        private void LateUpdate()
        {
            integratedFrames?.Sample();
        }

        private IEnumerator Integrated(string folder, string role)
        {
            Application.runInBackground = true;
            Require(!Debug.isDebugBuild && Directory.Exists(folder), "Expected a local benchmark release.");
            var fighter = role == "BenchA";
            var path = Path.Combine(folder, role);
            var stamp = Mmorpg.Client.Core.ClientBuildInfo.Load().Stamp;
            var result = new Result { commit = stamp.Commit, treeDirty = stamp.Dirty };
            var session = client.Session;
            yield return Until(() => client.IsContentReady, "Content", 90);
            var url = session.Settings.GameServiceBaseUrl;
            Require(url == "http://127.0.0.1:5500", "Only the isolated local gateway is supported.");
            probe = hub.Session.Benchmark = new BenchmarkProbe(role);
            using (var api = new ApiClient(15))
            {
                AuthResponse registration = null;
                CharacterResponse character = null;
                LoginAccountRequest login = null;
                yield return LiveStackAccount.CreateAccountAndCharacter(api, url, role, (account, created) =>
                {
                    registration = account;
                    character = created;
                }, request => login = request);
                yield return api.Logout(url, registration.sessionToken, () => { }, _ => failed = true);
                if (fighter)
                {
                    Signal(path + ".request", Guid.Parse(character.id).ToString("D"));
                    yield return Until(() => File.Exists(path + ".granted"), "Equipment grant", 90);
                }
                probe.Mark("input", "login");
                AuthResponse auth = null;
                yield return api.Login(url, login, value => auth = value, _ => failed = true);
                Require(auth != null && !failed, "Benchmark login failed.");
                session.SignIn(auth);
                ShardResponse[] shards = null;
                yield return api.GetShards(url, value => shards = value, _ => failed = true);
                var shard = shards?.SingleOrDefault(candidate => candidate.id == "local-shard-2");
                Require(shard != null && shard.isOnline && shard.worldId == "development-world-2", "Shard unavailable.");
                Require(WorldSceneCatalog.TryResolveScene(shard.worldId, out var scene, out var error), error);
                result.scene = scene;
                session.Select(character, shard);
                yield return Enter(api, character, shard, scene);
                probe.Mark("frame", "login", probe.Actor.ToString());
                Signal(path + ".ready", probe.Actor.ToString());
                yield return Until(() => File.Exists(Path.Combine(folder, "go")), "Admission", 1200);
                probe.Fighter = ulong.Parse(File.ReadAllText(Path.Combine(folder, "BenchA.ready")));
                hud.TrackFighter(probe.Fighter);
                client.Measurements.StartRecording(role, 5f);
                result.recordingStartUtc = Utc();
                integratedFrames = new CrowdFrames();
                StartCoroutine(StopWithLoad(folder, result));
                if (fighter)
                {
                    yield return EquipSword();
                }
                yield return FirstMove(fighter ? 0 : -2);
                if (fighter)
                {
                    yield return Until(() => File.Exists(Path.Combine(folder, "watching")), "Second player", 90);
                    yield return Encounter();
                }
                else
                {
                    var camera = world.LocalPlayer.PlayerCamera;
                    camera.RotateYaw(90 - camera.Yaw);
                    Signal(Path.Combine(folder, "watching"), "ready");
                    yield return VisibleDamage();
                }

                Require(integratedFrames != null, "The encounter outlasted the steady load.");
                Signal(path + ".played", "complete");
                var end = Time.realtimeSinceStartup + 2400f;
                var next = 0f;
                var turn = 0;
                var finish = Path.Combine(folder, "finish");
                while (!File.Exists(finish))
                {
                    Require(!failed && Time.realtimeSinceStartup < end && hub.Session.IsJoined, "Lost live session.");
                    if (Time.realtimeSinceStartup >= next)
                    {
                        next = Time.realtimeSinceStartup + 4f;
                        world.LocalPlayer.MoveTo(new Vector3(fighter ? 0 : -2, 0, ++turn % 2 == 0 ? -44 : -34));
                    }
                    yield return new WaitForSecondsRealtime(0.1f);
                }
                yield return Until(() => integratedFrames == null, "End of the steady load");
                var before = inventory.State.ConfirmedSnapshot.CoherenceSignature();
                var health = combat.BenchmarkHealth;
                Require(health > 0, "Missing authoritative health.");
                probe.Mark("input", "rejoin");
                yield return Depart();
                ClientSceneLoader.LoadCharacterSelect();
                yield return new WaitForSecondsRealtime(2f);
                session.Select(character, shard);
                yield return Enter(api, character, shard, scene);
                Require(combat.BenchmarkHealth >= health && before == inventory.State.ConfirmedSnapshot.CoherenceSignature(),
                    "Health or inventory did not survive rejoin.");
                probe.Mark("frame", "rejoin", probe.Actor.ToString());
                yield return Depart();
            }
            Require(!failed, "Client error during the benchmark.");
            File.WriteAllLines(path + ".trace", probe.Lines);
            Signal(path + ".json", JsonUtility.ToJson(result, true));
            Application.Quit(0);
        }

        // The bots leave after the steady load, so only this window has the full population. The
        // player goes on until the server asks it to finish.
        private IEnumerator StopWithLoad(string folder, Result result)
        {
            var ended = Path.Combine(folder, "steady.ended");
            while (!File.Exists(ended))
            {
                yield return new WaitForSecondsRealtime(0.1f);
            }
            result.phases = new[] { integratedFrames.End("live") };
            integratedFrames = null;
            result.summary = client.Measurements.StopRecording();
            result.recordingEndUtc = Utc();
        }

        private static void Signal(string path, string value)
        {
            File.WriteAllText(path + ".tmp", value);
            File.Move(path + ".tmp", path);
        }

        private IEnumerator Enter(ApiClient api, CharacterResponse character, ShardResponse shard, string scene)
        {
            var session = client.Session;
            WorldJoinResult join = null;
            yield return new WorldJoin(session, api, hub.Session).Run(
                character.id, character.name, shard.id, shard.worldId, ticket => true, value => join = value);
            Require(join.Status == WorldJoinStatus.Joined,
                $"Benchmark join failed ({join.Status}, {join.TicketError?.Code}, {join.JoinError?.Code}).");
            session.EnterWorld(join.Session);
            var load = ClientSceneLoader.LoadWorldScene(scene);
            yield return load;
            Require(load.Status == AsyncOperationStatus.Succeeded, "World load failed.");
            yield return Until(() => world != null && world.IsWorldShown && world.LocalPlayer != null
                && world.LocalPlayer.IsServerAuthoritative && combat.BenchmarkHealth > 0, "Playable world", 90);
            inventory.EnsureFullState();
            yield return Until(() => inventory.State.CanMutate, "Loading inventory");
            yield return new WaitForEndOfFrame();
        }

        private IEnumerator Depart()
        {
            var id = client.Session.ActiveSimulationSession.simulationSessionId;
            yield return hub.Session.Leave(id, _ => { }, _ => failed = true);
            Require(!failed && !hub.Session.IsJoined && client.Session.LeaveWorld(id), "Graceful exit failed.");
        }

        private IEnumerator EquipSword()
        {
            ui.SetInventoryOpen(true);
            ui.SetEquipmentOpen(true);
            var sword = inventory.State.ConfirmedSnapshot.PermanentInventory.Slots
                .Single(slot => slot.Item?.DefinitionId == "weapon.iron_sword").Item;
            probe.Mark("input", "inventory");
            Require(inventory.TryEquip(sword, "main_hand", out var error), error);
            if (inventory.State.FullSnapshot.Equipment.Any(s => s.Item?.ItemInstanceId == sword.ItemInstanceId))
            {
                probe.Mark("prediction", "inventory");
            }
            yield return Until(() => probe.Requests.ContainsKey("inventory"), "Inventory request");
            var key = probe.Requests["inventory"];
            yield return Until(() => probe.Confirmed.Contains(key) && !inventory.State.HasPendingOperations
                && inventory.State.ConfirmedSnapshot.Equipment.Any(s => s.Item?.ItemInstanceId == sword.ItemInstanceId),
                "Equipping sword");
            yield return new WaitForEndOfFrame();
            Require(ui.IsEquipmentOpen && ui.IsInventoryOpen, "Inventory did not open.");
            probe.Mark("frame", "inventory", key);
            ui.SetInventoryOpen(false);
            ui.SetEquipmentOpen(false);
        }

        private IEnumerator FirstMove(int x)
        {
            var player = world.LocalPlayer;
            var start = player.transform.position;
            var destination = new Vector3(x, 0, -44);
            probe.Mark("input", "move");
            player.MoveTo(destination);
            yield return Until(() => Horizontal(start, player.transform.position) > 0.01f, "Local movement");
            probe.Mark("prediction", "move");
            yield return Until(() => probe.Ack != null && player.TryGetAuthoritativePosition(out var p)
                && Horizontal(p, start) > 0.01f, "Authoritative movement");
            yield return new WaitForEndOfFrame();
            probe.Mark("frame", "move", probe.Ack);
            yield return Until(() => player.TryGetAuthoritativePosition(out var p)
                && Horizontal(p, destination) < 0.9f, "Walking to the meadow", 60);
        }

        private IEnumerator Encounter()
        {
            var player = world.LocalPlayer;
            var wolf = actors.Views.OfType<MobView>().Where(m => m.ActorDefinitionId == "mob.grey_wolf")
                .OrderBy(m => Horizontal(m.TargetPosition, player.transform.position)).First();
            var target = wolf.TargetEntityId;
            player.Approach(wolf.TargetPosition, 1f);
            yield return Until(() => Horizontal(wolf.TargetPosition, player.transform.position) < 1.6f, "Wolf approach");
            player.StopMoving();
            var look = wolf.TargetPosition - player.transform.position;
            var camera = player.PlayerCamera;
            camera.RotateYaw(Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg - camera.Yaw);
            yield return new WaitForSecondsRealtime(0.8f);
            var damage = StartCoroutine(VisibleDamage());
            probe.Mark("input", "ability", target.ToString());
            Require(skills.TryUseAbility("ability.heavy_strike", target, out var id, out var error), error);
            var key = id.ToString("N");
            yield return Until(() => probe.Confirmed.Contains(key), "Heavy Strike");
            yield return damage;
            probe.Mark("frame", "ability", key);
            Require(combat.TryAttackTarget(target, out _, out error), error);
            yield return Until(() => loot.State.NearbyCorpses.Any(c => c.IsLootable && !c.IsEmpty), "Lootable wolf");
            var corpse = loot.State.NearbyCorpses.First(c => c.IsLootable && !c.IsEmpty);
            Require(loot.TryOpen(corpse.CorpseId, out error), error);
            yield return Until(() => loot.State.CanMutate, "Opening corpse");
            var revision = inventory.State.KnownItemStateRevision;
            ui.SetInventoryOpen(true);
            probe.Mark("input", "loot");
            Require(loot.TryLootAll(out error), error);
            if (loot.State.ShownView?.Sections.SelectMany(s => s.Slots).All(s => s.Item == null) == true)
            {
                probe.Mark("prediction", "loot");
            }
            yield return Until(() => probe.Requests.ContainsKey("loot"), "Loot request");
            var take = probe.Requests["loot"];
            yield return Until(() => probe.Confirmed.Contains(take) && !inventory.State.HasPendingOperations
                && inventory.State.KnownItemStateRevision > revision, "Receiving loot");
            yield return new WaitForEndOfFrame();
            probe.Mark("frame", "loot", take);
            ui.SetInventoryOpen(false);
        }

        private IEnumerator VisibleDamage()
        {
            // The HUD shows the hit after coroutines resume, so look at the end of the same frame.
            var frame = new WaitForEndOfFrame();
            var deadline = Time.realtimeSinceStartup + 60f;
            while (hud.VisibleHit == null)
            {
                Require(!failed && Time.realtimeSinceStartup < deadline, "Damage in the shared encounter timed out.");
                yield return frame;
            }
            probe.Mark("frame", "damage", hud.VisibleHit);
        }
    }
}
#endif
