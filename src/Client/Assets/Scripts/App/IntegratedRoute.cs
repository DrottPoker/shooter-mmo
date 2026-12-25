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
        // Without a limit the two players take the processors that the server and the bots on the
        // same workstation need.
        private const int LiveFrameLimit = 120;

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
            Application.targetFrameRate = LiveFrameLimit;
            Require(!Debug.isDebugBuild && Directory.Exists(folder), "Expected a local benchmark release.");
            var fighter = role == "BenchA";
            var path = Path.Combine(folder, role);
            var stamp = Mmorpg.Client.Core.ClientBuildInfo.Load().Stamp;
            var result = new Result { commit = stamp.Commit, treeDirty = stamp.Dirty };
            var session = client.Session;
            yield return Until(() => client.IsContentReady, "Content", 90);
            var url = session.Settings.DirectoryServiceBaseUrl;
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
                Signal(path + ".request", Guid.Parse(character.id).ToString("D"));
                yield return Until(() => File.Exists(path + ".granted"), "Equipment grant", 90);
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
                // From here on a failure is one of the game under load.
                failure = path + ".failure";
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
                yield return Repeat(folder, fighter ? 0 : -2);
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
            failure = null;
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

        // Until the server ends the run, repeat one action for each way through the server, so that a
        // run gives a distribution of response times: movement, items through the database and abilities.
        private IEnumerator Repeat(string folder, int x)
        {
            var finish = Path.Combine(folder, "finish");
            var end = Time.realtimeSinceStartup + 2400f;
            var near = false;
            var destination = Vector3.zero;
            for (var step = 0; !File.Exists(finish); step++)
            {
                var next = Time.realtimeSinceStartup + 4f;
                if (step % 4 == 3)
                {
                    yield return Mend(destination, step.ToString());
                }
                else
                {
                    near = !near;
                    destination = new Vector3(x, 0, near ? -34 : -44);
                    yield return Turn(destination, step.ToString());
                    if (step % 2 == 0)
                    {
                        yield return ChangeSword("swap", step.ToString());
                    }
                }
                while (Time.realtimeSinceStartup < next && !File.Exists(finish))
                {
                    Require(!failed && Time.realtimeSinceStartup < end && hub.Session.IsJoined, "Lost live session.");
                    yield return new WaitForSecondsRealtime(0.1f);
                }
            }
        }

        private IEnumerator Turn(Vector3 destination, string key)
        {
            var player = world.LocalPlayer;
            var previous = player.ConfirmedPathId;
            Require(player.TryGetAuthoritativePosition(out var start), "Missing authoritative position.");
            probe.Mark("input", "turn", key);
            player.MoveTo(destination);
            yield return Until(() => player.ConfirmedPathId != 0 && player.ConfirmedPathId != previous
                && player.TryGetAuthoritativePosition(out var p) && Horizontal(p, start) > 0.01f, "Turn");
            yield return new WaitForEndOfFrame();
            probe.Mark("frame", "turn", key);
        }

        private IEnumerator Mend(Vector3 destination, string key)
        {
            // The worker refuses the cast while it still walks the player. Without new snapshots the
            // player only seems to stand still, so it must also have arrived.
            var still = Time.realtimeSinceStartup;
            Require(world.LocalPlayer.TryGetAuthoritativePosition(out var last), "Missing authoritative position.");
            yield return Until(() =>
            {
                world.LocalPlayer.TryGetAuthoritativePosition(out var p);
                if (Horizontal(p, last) > 0.001f)
                {
                    last = p;
                    still = Time.realtimeSinceStartup;
                }
                return Horizontal(p, destination) < 0.9f && Time.realtimeSinceStartup - still > 0.5f;
            }, "Standing still");
            probe.Mark("input", "mend", key);
            yield return Use("ability.mend", 0, "Mend", null, _ => { });
            yield return new WaitForEndOfFrame();
            probe.Mark("frame", "mend", key);
        }

        // Uses the ability until the worker accepts it, as a player presses again. An overloaded worker
        // runs late, so it refuses what looks ready here. The caller marked the input, so the whole
        // wait counts.
        private IEnumerator Use(string ability, ulong target, string step, Func<IEnumerator> prepare, Action<string> accepted)
        {
            var end = Time.realtimeSinceStartup + 30f;
            while (true)
            {
                Require(skills.TryUseAbility(ability, target, out var id, out var error), error);
                var key = id.ToString("N");
                string refusal = null;
                yield return Until(() => probe.Confirmed.Contains(key) || probe.Refused.TryGetValue(key, out refusal), step);
                if (refusal == null)
                {
                    accepted(key);
                    yield break;
                }
                Require(Time.realtimeSinceStartup < end, $"{step} was refused for 30 seconds, last with {refusal}.");
                yield return new WaitForSecondsRealtime(0.2f);
                if (prepare != null)
                {
                    yield return prepare();
                }
            }
        }

        private IEnumerator EquipSword()
        {
            ui.SetInventoryOpen(true);
            ui.SetEquipmentOpen(true);
            yield return ChangeSword("inventory");
            Require(ui.IsEquipmentOpen && ui.IsInventoryOpen, "Inventory did not open.");
            ui.SetInventoryOpen(false);
            ui.SetEquipmentOpen(false);
        }

        // Equips the sword, or puts an equipped one back. Without a key the frame names the operation.
        private IEnumerator ChangeSword(string action, string key = null)
        {
            var snapshot = inventory.State.ConfirmedSnapshot;
            var bag = snapshot.PermanentInventory;
            var held = snapshot.Equipment.FirstOrDefault(slot => slot.SlotId == "main_hand")?.Item;
            var sword = held ?? bag.Slots.First(slot => slot.Item?.DefinitionId == "weapon.iron_sword").Item;
            bool Equipped(CharacterInventorySnapshot state) =>
                state.Equipment.Any(slot => slot.Item?.ItemInstanceId == sword.ItemInstanceId);

            probe.Requests.Remove("inventory");
            probe.Mark("input", action, key ?? "-");
            string error;
            Require(held == null ? inventory.TryEquip(sword, "main_hand", out error)
                : inventory.TryUnequip(sword, bag.ContainerId, bag.Slots.First(slot => slot.Item == null).SlotIndex, out error), error);
            if (Equipped(inventory.State.FullSnapshot) == (held == null))
            {
                probe.Mark("prediction", action);
            }
            yield return Until(() => probe.Requests.ContainsKey("inventory"), "Inventory request");
            var request = probe.Requests["inventory"];
            yield return Until(() => probe.Confirmed.Contains(request) && !inventory.State.HasPendingOperations
                && Equipped(inventory.State.ConfirmedSnapshot) == (held == null), "Changing the sword");
            yield return new WaitForEndOfFrame();
            probe.Mark("frame", action, key ?? request);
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
            IEnumerator Approach()
            {
                player.Approach(wolf.TargetPosition, 1f);
                yield return Until(() => Horizontal(wolf.TargetPosition, player.transform.position) < 1.6f, "Wolf approach");
                player.StopMoving();
            }
            yield return Approach();
            var look = wolf.TargetPosition - player.transform.position;
            var camera = player.PlayerCamera;
            camera.RotateYaw(Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg - camera.Yaw);
            yield return new WaitForSecondsRealtime(0.8f);
            var damage = StartCoroutine(VisibleDamage());
            probe.Mark("input", "ability", target.ToString());
            string key = null;
            yield return Use("ability.heavy_strike", target, "Heavy Strike", Approach, value => key = value);
            yield return damage;
            probe.Mark("frame", "ability", key);
            Require(combat.TryAttackTarget(target, out _, out var error), error);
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
