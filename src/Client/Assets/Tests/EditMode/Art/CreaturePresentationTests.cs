using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameSimulation;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Editor.Actors;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The creatures with clips of their own, their gaits, attacks, and corpses. See
    // docs/ART_PIPELINE.md and docs/UNITY_CLIENT_ARCHITECTURE.md.
    public sealed class CreaturePresentationTests
    {
        private GameObject instance;

        [TearDown]
        public void DestroyInstance()
        {
            if (instance != null)
            {
                Object.DestroyImmediate(instance);
            }
        }

        [TestCase(CreaturePresentationBuilder.WolfModel, CreatureLocomotion.IdleClip)]
        [TestCase(CreaturePresentationBuilder.WolfModel, CreatureLocomotion.AttackClip)]
        [TestCase(CreaturePresentationBuilder.WolfModel, CreatureLocomotion.WalkClip)]
        [TestCase(CreaturePresentationBuilder.WolfModel, CreatureLocomotion.RunClip)]
        [TestCase(CreaturePresentationBuilder.WolfModel, CreatureLocomotion.DeathClip)]
        [TestCase(CreaturePresentationBuilder.CrabModel, CreatureLocomotion.IdleClip)]
        [TestCase(CreaturePresentationBuilder.CrabModel, CreatureLocomotion.RunClip)]
        [TestCase(CreaturePresentationBuilder.CrabModel, CreatureLocomotion.AttackClip)]
        [TestCase(CreaturePresentationBuilder.CrabModel, CreatureLocomotion.AlternateAttackClip)]
        [TestCase(CreaturePresentationBuilder.CrabModel, CreatureLocomotion.DeathClip)]
        [TestCase(CreaturePresentationBuilder.ScorpionModel, CreatureLocomotion.IdleClip)]
        [TestCase(CreaturePresentationBuilder.ScorpionModel, CreatureLocomotion.WalkClip)]
        [TestCase(CreaturePresentationBuilder.ScorpionModel, CreatureLocomotion.RunClip)]
        [TestCase(CreaturePresentationBuilder.ScorpionModel, CreatureLocomotion.AttackClip)]
        [TestCase(CreaturePresentationBuilder.ScorpionModel, CreatureLocomotion.AlternateAttackClip)]
        [TestCase(CreaturePresentationBuilder.ScorpionModel, CreatureLocomotion.DeathClip)]
        [TestCase(CreaturePresentationBuilder.RabbitModel, CreatureLocomotion.IdleClip)]
        [TestCase(CreaturePresentationBuilder.RabbitModel, CreatureLocomotion.HopClip)]
        [TestCase(CreaturePresentationBuilder.RabbitModel, CreatureLocomotion.DeathClip)]
        public void CreatureClipsClearTheGround(string model, string name)
        {
            var clip = AssetDatabase.LoadAllAssetsAtPath(model).OfType<AnimationClip>().Single(c => c.name == name);
            instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(model));
            var skin = instance.GetComponentInChildren<SkinnedMeshRenderer>();
            var mesh = new Mesh();
            var vertices = new List<Vector3>();
            try
            {
                // Check the pads between keys too. The toes can swing through the floor on lift-off.
                var samples = Mathf.RoundToInt(2f * clip.length * clip.frameRate);
                Assert.That(samples, Is.Positive);
                for (var sample = 0; sample <= samples; sample++)
                {
                    clip.SampleAnimation(instance, clip.length * sample / samples);
                    skin.BakeMesh(mesh);
                    mesh.GetVertices(vertices);
                    Assert.That(vertices, Is.Not.Empty);
                    var toModel = instance.transform.worldToLocalMatrix * skin.transform.localToWorldMatrix;
                    var lowest = float.PositiveInfinity;
                    foreach (var vertex in vertices)
                    {
                        lowest = Mathf.Min(lowest, toModel.MultiplyPoint3x4(vertex).y);
                    }

                    Assert.That(lowest, Is.GreaterThan(-0.012f), $"{name} at sample {sample}");
                }
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        // Rebuilding preserves the controllers, prefabs and artist-owned material overrides.
        [Test]
        public void BuildingTheCreaturesAgainRewritesNothing()
        {
            var paths = new[]
            {
                CreaturePresentationBuilder.WolfController,
                CreaturePresentationBuilder.FeralWolfPrefab,
                CreaturePresentationBuilder.FeralAlphaPrefab,
                CreaturePresentationBuilder.GreyWolfPrefab,
                CreaturePresentationBuilder.CrabController,
                CreaturePresentationBuilder.CrabPrefab,
                CreaturePresentationBuilder.ScorpionController,
                CreaturePresentationBuilder.ScorpionPrefab,
                CreaturePresentationBuilder.RabbitController,
                CreaturePresentationBuilder.RabbitPrefab,
            };
            paths = paths.Concat(paths.Where(path => path.EndsWith(".prefab", System.StringComparison.Ordinal))
                .Select(CreaturePresentationBuilder.AppearancePath)).ToArray();
            var before = paths.Select(path => System.IO.File.ReadAllText(path) + System.IO.File.ReadAllText(path + ".meta")).ToArray();

            CreaturePresentationBuilder.Build();

            for (var index = 0; index < paths.Length; index++)
            {
                var after = System.IO.File.ReadAllText(paths[index]) + System.IO.File.ReadAllText(paths[index] + ".meta");
                Assert.That(after, Is.EqualTo(before[index]), paths[index] + " was rewritten");
            }
        }

        [Test]
        public void TheWolfControllerBlendsWalkAndRunBySpeedAndStandsInIdle()
        {
            var controller = Controller();
            Assert.That(
                controller.parameters.Select(parameter => (parameter.name, parameter.type)),
                Is.EquivalentTo(new[]
                {
                    (CreatureLocomotion.SpeedParameter, AnimatorControllerParameterType.Float),
                    (CreatureLocomotion.MovingParameter, AnimatorControllerParameterType.Bool),
                    (CreatureLocomotion.RateParameter, AnimatorControllerParameterType.Float),
                    (CreatureLocomotion.AttackParameter, AnimatorControllerParameterType.Trigger),
                    (CreatureLocomotion.DeadParameter, AnimatorControllerParameterType.Bool),
                }));
            Assert.That(
                controller.parameters.Single(parameter => parameter.name == CreatureLocomotion.RateParameter).defaultFloat,
                Is.EqualTo(1f));
            Assert.That(controller.layers, Has.Length.EqualTo(1));

            var machine = controller.layers[0].stateMachine;
            var states = States(machine);
            Assert.That(
                states.Keys,
                Is.EquivalentTo(new[]
                {
                    CreatureLocomotion.IdleState, CreatureLocomotion.LocomotionState,
                    CreatureLocomotion.AttackState, CreatureLocomotion.DeathState,
                }));
            var idle = states[CreatureLocomotion.IdleState];
            var locomotion = states[CreatureLocomotion.LocomotionState];
            Assert.That(machine.defaultState, Is.SameAs(idle));
            Assert.That(Clip(idle.motion, CreatureLocomotion.IdleClip).isLooping, Is.True);

            Assert.That(locomotion.speedParameterActive, Is.True);
            Assert.That(locomotion.speedParameter, Is.EqualTo(CreatureLocomotion.RateParameter));
            var tree = locomotion.motion as BlendTree;
            Assert.That(tree, Is.Not.Null);
            Assert.That(tree.blendType, Is.EqualTo(BlendTreeType.Simple1D));
            Assert.That(tree.blendParameter, Is.EqualTo(CreatureLocomotion.SpeedParameter));
            Assert.That(tree.useAutomaticThresholds, Is.False);
            Assert.That(tree.children, Has.Length.EqualTo(2));
            Assert.That(Clip(tree.children[0].motion, CreatureLocomotion.WalkClip).isLooping, Is.True);
            Assert.That(tree.children[0].threshold, Is.EqualTo(CreaturePresentationBuilder.WolfWalkSpeed));
            Assert.That(Clip(tree.children[1].motion, CreatureLocomotion.RunClip).isLooping, Is.True);
            Assert.That(tree.children[1].threshold, Is.EqualTo(CreaturePresentationBuilder.WolfRunSpeed));

            AssertTransition(idle, locomotion, AnimatorConditionMode.If, CreatureLocomotion.MovingParameter);
            AssertTransition(locomotion, idle, AnimatorConditionMode.IfNot, CreatureLocomotion.MovingParameter);
        }

        [Test]
        public void TheWolfBitesOverWhatItDoesAndFallsIntoDeathWhileDead()
        {
            var machine = Controller().layers[0].stateMachine;
            var states = States(machine);
            var attack = states[CreatureLocomotion.AttackState];
            var death = states[CreatureLocomotion.DeathState];
            Assert.That(Clip(attack.motion, CreatureLocomotion.AttackClip).isLooping, Is.False);
            // Death holds its last pose, lying on the ground.
            Assert.That(Clip(death.motion, CreatureLocomotion.DeathClip).isLooping, Is.False);
            Assert.That(machine.anyStateTransitions, Has.Length.EqualTo(2));

            var bite = machine.anyStateTransitions.Single(transition => transition.destinationState == attack);
            Assert.That(bite.canTransitionToSelf, Is.False);
            Assert.That(bite.hasExitTime, Is.False);
            Assert.That(bite.duration, Is.EqualTo(CreatureLocomotion.AttackCrossfadeSeconds));
            Assert.That(
                bite.conditions.Select(condition => (condition.mode, condition.parameter)),
                Is.EquivalentTo(new[]
                {
                    (AnimatorConditionMode.If, CreatureLocomotion.AttackParameter),
                    (AnimatorConditionMode.IfNot, CreatureLocomotion.DeadParameter),
                }));

            // At its end the bite goes back to what the creature does.
            Assert.That(
                attack.transitions.Select(transition => (transition.destinationState.name, transition.hasExitTime, transition.conditions.Single().mode)),
                Is.EquivalentTo(new[]
                {
                    (CreatureLocomotion.LocomotionState, true, AnimatorConditionMode.If),
                    (CreatureLocomotion.IdleState, true, AnimatorConditionMode.IfNot),
                }));

            var fall = machine.anyStateTransitions.Single(transition => transition.destinationState == death);
            Assert.That(fall.canTransitionToSelf, Is.False);
            Assert.That(fall.hasExitTime, Is.False);
            Assert.That(fall.duration, Is.EqualTo(CreatureLocomotion.DeathCrossfadeSeconds));
            Assert.That(fall.conditions.Single().mode, Is.EqualTo(AnimatorConditionMode.If));
            Assert.That(fall.conditions.Single().parameter, Is.EqualTo(CreatureLocomotion.DeadParameter));
            AssertTransition(death, states[CreatureLocomotion.IdleState], AnimatorConditionMode.IfNot, CreatureLocomotion.DeadParameter);
        }

        [TestCase(CreaturePresentationBuilder.GreyWolfPrefab, 1f, "M_Wolf", "mob.grey_wolf")]
        [TestCase(CreaturePresentationBuilder.CrabPrefab, 1f, "M_Crab", "mob.reef_crab")]
        [TestCase(CreaturePresentationBuilder.FeralWolfPrefab, 1f, "M_Wolf", "mob.feral_wolf")]
        [TestCase(CreaturePresentationBuilder.FeralAlphaPrefab, CreaturePresentationBuilder.FeralAlphaScale, "M_Wolf", "mob.feral_alpha")]
        [TestCase(CreaturePresentationBuilder.ScorpionPrefab, CreaturePresentationBuilder.ScorpionScale, "M_Scorpion", "mob.scorpion")]
        [TestCase(CreaturePresentationBuilder.RabbitPrefab, 1f, "M_Rabbit", "mob.rabbit")]
        public void EachCreatureShowsItsOwnModelAndUsesItsProfileSpeeds(string prefabPath, float scale, string material, string actorId)
        {
            var rabbit = prefabPath == CreaturePresentationBuilder.RabbitPrefab;
            var crab = prefabPath == CreaturePresentationBuilder.CrabPrefab;
            var (modelPath, controllerPath) = prefabPath switch
            {
                CreaturePresentationBuilder.CrabPrefab =>
                    (CreaturePresentationBuilder.CrabModel, CreaturePresentationBuilder.CrabController),
                CreaturePresentationBuilder.ScorpionPrefab =>
                    (CreaturePresentationBuilder.ScorpionModel, CreaturePresentationBuilder.ScorpionController),
                CreaturePresentationBuilder.RabbitPrefab =>
                    (CreaturePresentationBuilder.RabbitModel, CreaturePresentationBuilder.RabbitController),
                _ => (CreaturePresentationBuilder.WolfModel, CreaturePresentationBuilder.WolfController)
            };
            var catalog = new WorldActorEditorService(WorldActorEditorPaths.CreateDefault()).Load().Catalog;
            var actor = catalog.actors.Single(entry => entry.id == actorId);
            var profile = catalog.locomotionProfiles.Single(entry => entry.id == actor.locomotionProfileId);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.That(prefab, Is.Not.Null);
            // The root keeps the actor's own scale, so its interaction bounds stay in meters, and
            // the presentation adds its colliders at run time.
            Assert.That(prefab.transform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(prefab.GetComponent<Renderer>(), Is.Null);
            Assert.That(prefab.GetComponentsInChildren<Collider>(true), Is.Empty);

            var model = prefab.transform.Find(CreaturePresentationBuilder.ModelName);
            Assert.That(model, Is.Not.Null);
            Assert.That(
                AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromOriginalSource(model.gameObject)),
                Is.EqualTo(modelPath));
            Assert.That(model.localScale, Is.EqualTo(Vector3.one * scale));

            var animator = model.GetComponent<Animator>();
            Assert.That(animator, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(animator.runtimeAnimatorController), Is.EqualTo(controllerPath));
            Assert.That(animator.avatar, Is.Not.Null);
            Assert.That(animator.avatar.isValid, Is.True);
            Assert.That(animator.avatar.isHuman, Is.False);
            // The game moves the Mob; the clips play in place.
            Assert.That(animator.applyRootMotion, Is.False);
            Assert.That(animator.cullingMode, Is.EqualTo(AnimatorCullingMode.CullUpdateTransforms));

            var creature = prefab.GetComponent<CreatureAnimator>();
            Assert.That(creature, Is.Not.Null);
            Assert.That(creature.Animator, Is.SameAs(animator));
            Assert.That(creature.WalkSpeed, Is.EqualTo(profile.patrolSpeed));
            Assert.That(creature.RunSpeed, Is.EqualTo(profile.walkSpeed));
            Assert.That(creature.FollowsGround, Is.EqualTo(crab));
            var controller = (AnimatorController)animator.runtimeAnimatorController;
            var motion = States(controller.layers[0].stateMachine)[CreatureLocomotion.LocomotionState].motion;
            if (rabbit || crab)
            {
                Assert.That(Clip(motion, rabbit ? CreatureLocomotion.HopClip : CreatureLocomotion.RunClip, modelPath).isLooping, Is.True);
            }
            else
            {
                var tree = (BlendTree)motion;
                Assert.That(tree.children.Select(child => child.threshold), Is.EqualTo(new[] { creature.WalkSpeed, creature.RunSpeed }));
            }

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            Assert.That(renderers, Has.Length.EqualTo(1));
            Assert.That(renderers[0], Is.InstanceOf<SkinnedMeshRenderer>());
            var variant = renderers[0].sharedMaterials.Single();
            Assert.That(AssetDatabase.GetAssetPath(variant), Is.EqualTo(CreaturePresentationBuilder.AppearancePath(prefabPath)));
            Assert.That(variant.parent, Is.SameAs(ArtModelImportRules.FindProjectMaterial(material)));
            Assert.That(variant.GetTexture("_BaseMap"), Is.Not.Null);
            Assert.That(variant.HasColor("_BaseColor"), Is.True);

            // A Mob shows an instance, which culls its pose off screen as the prefab does.
            instance = Object.Instantiate(prefab);
            Assert.That(instance.GetComponent<CreatureAnimator>().Animator.cullingMode, Is.EqualTo(AnimatorCullingMode.CullUpdateTransforms));
        }

        [Test]
        public void TheFeralAlphaDefaultsToADarkerWolfCoat()
        {
            var wolf = ArtModelImportRules.FindProjectMaterial("M_Wolf");
            var alpha = CreaturePresentationBuilder.CreateAppearance(CreaturePresentationBuilder.FeralAlphaPrefab, wolf);
            try
            {
                Assert.That(alpha.shader, Is.SameAs(wolf.shader));
                Assert.That(alpha.GetTexture("_BaseMap"), Is.SameAs(wolf.GetTexture("_BaseMap")));
                var tint = alpha.GetColor("_BaseColor");
                var coat = wolf.GetColor("_BaseColor");
                Assert.That(tint.r, Is.LessThan(coat.r));
                Assert.That(tint.g, Is.LessThan(coat.g));
                Assert.That(tint.b, Is.LessThan(coat.b));
            }
            finally
            {
                Object.DestroyImmediate(alpha);
            }
        }

        [Test]
        public void MobTextureAndTintOverridesDoNotChangeTheModelOrItsOtherVariants()
        {
            var wolf = ArtModelImportRules.FindProjectMaterial("M_Wolf");
            var original = wolf.GetTexture("_BaseMap");
            var tint = wolf.GetColor("_BaseColor");
            var sibling = AssetDatabase.LoadAssetAtPath<Material>(
                CreaturePresentationBuilder.AppearancePath(CreaturePresentationBuilder.GreyWolfPrefab));
            var previousTexture = sibling.GetTexture("_BaseMap");
            var previousTint = sibling.GetColor("_BaseColor");
            var variant = CreaturePresentationBuilder.CreateAppearance(CreaturePresentationBuilder.FeralWolfPrefab, wolf);
            try
            {
                variant.SetTexture("_BaseMap", Texture2D.blackTexture);
                variant.SetColor("_BaseColor", Color.cyan);
                Assert.That(variant.GetTexture("_BaseMap"), Is.SameAs(Texture2D.blackTexture));
                Assert.That(variant.GetColor("_BaseColor"), Is.EqualTo(Color.cyan));
                Assert.That(wolf.GetTexture("_BaseMap"), Is.SameAs(original));
                Assert.That(wolf.GetColor("_BaseColor"), Is.EqualTo(tint));
                Assert.That(sibling.GetTexture("_BaseMap"), Is.SameAs(previousTexture));
                Assert.That(sibling.GetColor("_BaseColor"), Is.EqualTo(previousTint));
            }
            finally
            {
                Object.DestroyImmediate(variant);
            }
        }

        [Test]
        public void CrabRestsOnTheSlopeWithoutMovingItsInteractionRoot()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CreaturePresentationBuilder.CrabPrefab);
            instance = Object.Instantiate(prefab);
            var creature = instance.GetComponent<CreatureAnimator>();
            var world = FixtureCollisionWorld.Create();
            var settings = new CharacterCollisionSettings(0.4f, 1.8f, 0.35f, 45f, 0.2f, 0.25f, 4);
            var rampHeight = 0.4f + 0.25f / Mathf.Cos(12f * Mathf.Deg2Rad);
            var position = new Vector3(0f, rampHeight - 0.001f, -7f);
            var yaw = Quaternion.Euler(0f, 160f, 0f);
            instance.transform.SetPositionAndRotation(position, yaw);
            var normal = Quaternion.Euler(12f, 0f, 0f) * Vector3.up;
            creature.LieDead(-1f);
            creature.AlignModel(world, settings);
            var skin = instance.GetComponentInChildren<SkinnedMeshRenderer>();
            var mesh = new Mesh();
            try
            {
                skin.BakeMesh(mesh);
                var lowest = mesh.vertices.Min(vertex =>
                    Vector3.Dot(skin.transform.TransformPoint(vertex) - position, normal));
                Assert.That(lowest, Is.EqualTo(0f).Within(0.005f));
                Assert.That(Vector3.Angle(creature.Animator.transform.up, normal), Is.LessThan(0.1f));
                Assert.That(instance.transform.position, Is.EqualTo(position));
                Assert.That(Quaternion.Angle(instance.transform.rotation, yaw), Is.LessThan(0.1f));
                instance.transform.position = Vector3.zero;
                creature.AlignModel(world, settings);
                Assert.That(Quaternion.Angle(creature.Animator.transform.rotation, yaw), Is.LessThan(0.1f));
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void CrabRunsSidewaysAndCollapsesUprightWhenItDies()
        {
            const string model = CreaturePresentationBuilder.CrabModel;
            instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(model));
            var skin = instance.GetComponentInChildren<SkinnedMeshRenderer>();
            var shell = skin.bones.Single(bone => bone.name == "Carapace");
            var fingers = skin.bones
                .Where(bone => bone.name.StartsWith("Finger_", System.StringComparison.Ordinal)).ToArray();
            Assert.That(fingers, Has.Length.EqualTo(2));
            Assert.That(fingers.All(bone => bone.position.z > shell.position.z), Is.True, "Both claws face forward.");
            var rest = shell.rotation;
            var height = shell.position.y;
            var run = CreaturePresentationBuilder.Clip(model, CreatureLocomotion.RunClip);
            run.SampleAnimation(instance, 0f);
            Assert.That(Quaternion.Angle(rest, shell.rotation), Is.InRange(85f, 95f));
            var death = CreaturePresentationBuilder.Clip(model, CreatureLocomotion.DeathClip);
            var frames = Mathf.RoundToInt(death.length * death.frameRate);
            for (var frame = 0; frame <= frames; frame++)
            {
                death.SampleAnimation(instance, death.length * frame / frames);
                Assert.That(Quaternion.Angle(rest, shell.rotation), Is.LessThan(15f));
                Assert.That(shell.position.y, Is.LessThanOrEqualTo(height + 0.005f));
            }

            // The shell pivot stays above the sand. Its underside must come to rest on it.
            var bones = skin.bones;
            var weights = skin.sharedMesh.boneWeights;
            var mesh = new Mesh();
            try
            {
                skin.BakeMesh(mesh);
                var vertices = mesh.vertices;
                for (var index = 0; index < bones.Length; index++)
                {
                    var bone = bones[index];
                    if (bone != shell && !bone.name.StartsWith("Tarsus", System.StringComparison.Ordinal)
                        && !bone.name.StartsWith("Palm_", System.StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var lowest = vertices.Where((vertex, i) => weights[i].boneIndex0 == index)
                        .Min(vertex => skin.transform.TransformPoint(vertex).y);
                    Assert.That(lowest, Is.EqualTo(0f).Within(0.005f), bone.name);
                }

                Assert.That(shell.position.y, Is.LessThan(height - 0.15f));
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void ScorpionRunKeepsTheShellAndStingSteadyWhileTheFeetStride()
        {
            const string model = CreaturePresentationBuilder.ScorpionModel;
            var run = CreaturePresentationBuilder.Clip(model, CreatureLocomotion.RunClip);
            Assert.That(run.isLooping, Is.True);
            instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(model));
            var bones = instance.GetComponentInChildren<SkinnedMeshRenderer>().bones;
            var shell = bones.Single(bone => bone.name == "Carapace");
            var sting = bones.Single(bone => bone.name == "Stinger");
            var foot = bones.Single(bone => bone.name == "Tarsus1_R");
            var shellMotion = new Bounds();
            var stingMotion = new Bounds();
            var stride = new Bounds();
            var samples = Mathf.RoundToInt(2f * run.length * run.frameRate);
            Assert.That(samples, Is.Positive);
            for (var sample = 0; sample <= samples; sample++)
            {
                run.SampleAnimation(instance, run.length * sample / samples);
                if (sample == 0)
                {
                    shellMotion.center = shell.position;
                    stingMotion.center = sting.position;
                    stride.center = foot.position;
                }

                shellMotion.Encapsulate(shell.position);
                stingMotion.Encapsulate(sting.position);
                stride.Encapsulate(foot.position);
            }

            Assert.That(shellMotion.size.y, Is.LessThan(0.01f));
            Assert.That(stingMotion.size.magnitude, Is.LessThan(0.04f));
            Assert.That(stride.size.z, Is.GreaterThan(0.18f));
        }

        [Test]
        public void TheRabbitHopsClearOfTheGroundAndCannotStrike()
        {
            var height = StandingHeight(CreaturePresentationBuilder.RabbitPrefab);
            Assert.That(height, Is.InRange(0.34f, 0.41f));
            var creature = instance.GetComponent<CreatureAnimator>();
            var animator = creature.Animator;
            creature.Bind(animator, creature.WalkSpeed, creature.RunSpeed);
            var controller = (AnimatorController)animator.runtimeAnimatorController;
            var states = States(controller.layers[0].stateMachine);
            Assert.That(states.Keys, Is.EquivalentTo(new[]
            {
                CreatureLocomotion.IdleState, CreatureLocomotion.LocomotionState, CreatureLocomotion.DeathState,
            }));
            Assert.That(controller.parameters.Any(p => p.name == CreatureLocomotion.AttackParameter), Is.False);
            creature.PlayAttack();
            Assert.That(animator.GetCurrentAnimatorStateInfo(0).IsName(CreatureLocomotion.IdleState), Is.True);

            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.SetBool(CreatureLocomotion.MovingParameter, true);
            animator.Play(CreatureLocomotion.LocomotionState, 0, 0.5f);
            animator.Update(0f);
            var skin = instance.GetComponentInChildren<SkinnedMeshRenderer>();
            var mesh = new Mesh();
            try
            {
                skin.BakeMesh(mesh);
                var lowest = mesh.vertices.Min(v => skin.transform.TransformPoint(v).y);
                Assert.That(lowest, Is.InRange(0.06f, 0.16f));
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        [TestCase(CreaturePresentationBuilder.ScorpionPrefab, 0.83f, 0.93f)]
        [TestCase(CreaturePresentationBuilder.CrabPrefab, 0.55f, 0.60f)]
        public void TwoAttacksAlternateAndRestartAfterDeath(string prefabPath, float minimum, float maximum)
        {
            var height = StandingHeight(prefabPath);
            Assert.That(height, Is.InRange(minimum, maximum));
            var creature = instance.GetComponent<CreatureAnimator>();
            var animator = creature.Animator;
            creature.Bind(animator, creature.WalkSpeed, creature.RunSpeed);
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Strike(CreatureLocomotion.AttackClip);
            Strike(CreatureLocomotion.AlternateAttackClip);
            Strike(CreatureLocomotion.AttackClip);
            creature.ShowLifeState(true);
            creature.PlayAttack();
            Assert.That(animator.GetBool(CreatureLocomotion.AttackParameter), Is.False);
            creature.ShowLifeState(false);
            animator.Update(0.3f);
            Strike(CreatureLocomotion.AttackClip);

            void Strike(string clip)
            {
                creature.PlayAttack();
                animator.Update(0f);
                animator.Update(0.2f);
                var active = animator.GetCurrentAnimatorClipInfo(0).Single(info => info.weight > 0.99f).clip;
                Assert.That(active.name, Is.EqualTo(clip));
                Assert.That(active.isLooping, Is.False);
                animator.Update(1f);
                animator.Update(0.3f);
                Assert.That(animator.GetCurrentAnimatorStateInfo(0).IsName(CreatureLocomotion.IdleState), Is.True);
            }
        }

        [Test]
        public void TheClipsPlayAtTheRateThatKeepsThePawsPlanted()
        {
            const float Walk = 1.4f;
            const float Run = 4.5f;
            const float WalkCycle = 0.6f;
            const float RunCycle = 0.4f;

            CreatureLocomotion.Evaluate(Walk, 1f, Walk, Run, WalkCycle, RunCycle, out var blend, out var rate);
            Assert.That(blend, Is.EqualTo(Walk));
            Assert.That(rate, Is.EqualTo(1f).Within(1e-5f));
            CreatureLocomotion.Evaluate(Run, 1f, Walk, Run, WalkCycle, RunCycle, out blend, out rate);
            Assert.That(blend, Is.EqualTo(Run));
            Assert.That(rate, Is.EqualTo(1f).Within(1e-5f));

            // Slower than the walk the walk slows down, but never below the minimum rate.
            CreatureLocomotion.Evaluate(0.7f, 1f, Walk, Run, WalkCycle, RunCycle, out blend, out rate);
            Assert.That(blend, Is.EqualTo(Walk));
            Assert.That(rate, Is.EqualTo(0.5f).Within(1e-5f));
            CreatureLocomotion.Evaluate(0f, 1f, Walk, Run, WalkCycle, RunCycle, out _, out rate);
            Assert.That(rate, Is.EqualTo(CreatureLocomotion.MinimumRate));

            // The Frostwolf Alpha's longer strides cover the same ground in fewer steps.
            CreatureLocomotion.Evaluate(Walk, 1.3f, Walk, Run, WalkCycle, RunCycle, out blend, out rate);
            Assert.That(blend, Is.EqualTo(Walk));
            Assert.That(rate, Is.EqualTo(1f / 1.3f).Within(1e-5f));
            CreatureLocomotion.Evaluate(Run * 1.3f, 1.3f, Walk, Run, WalkCycle, RunCycle, out blend, out rate);
            Assert.That(blend, Is.EqualTo(Run));
            Assert.That(rate, Is.EqualTo(1f).Within(1e-5f));

            // Between the gaits the blended stride covers the ground the creature moves.
            const float Speed = 3f;
            CreatureLocomotion.Evaluate(Speed, 1f, Walk, Run, WalkCycle, RunCycle, out blend, out rate);
            var weight = (blend - Walk) / (Run - Walk);
            var cycle = Mathf.Lerp(WalkCycle, RunCycle, weight);
            var stride = Mathf.Lerp(Walk * WalkCycle, Run * RunCycle, weight);
            Assert.That(weight, Is.InRange(0f, 1f));
            Assert.That(stride / (cycle / rate), Is.EqualTo(Speed).Within(1e-4f));
        }

        [Test]
        public void TheFeralAlphaStandsTheScaleOfTheFeralWolfTaller()
        {
            var wolf = StandingHeight(CreaturePresentationBuilder.FeralWolfPrefab);
            var alpha = StandingHeight(CreaturePresentationBuilder.FeralAlphaPrefab);
            Assert.That(wolf, Is.InRange(0.5f, 1.4f));
            Assert.That(alpha / wolf, Is.EqualTo(CreaturePresentationBuilder.FeralAlphaScale).Within(0.01f));
        }

        [TestCase(CreaturePresentationBuilder.FeralWolfPrefab)]
        [TestCase(CreaturePresentationBuilder.ScorpionPrefab)]
        [TestCase(CreaturePresentationBuilder.RabbitPrefab)]
        public void ACreatureCorpseLiesInTheLastPoseOfDeath(string prefabPath)
        {
            var standing = StandingHeight(prefabPath);
            var creature = instance.GetComponent<CreatureAnimator>();
            creature.LieDead(-1f);

            Assert.That(creature.IsDead, Is.True);
            var state = creature.Animator.GetCurrentAnimatorStateInfo(0);
            Assert.That(state.shortNameHash, Is.EqualTo(Animator.StringToHash(CreatureLocomotion.DeathState)));
            Assert.That(state.normalizedTime, Is.GreaterThanOrEqualTo(0.99f));
            // The body and tail drop to the ground.
            Assert.That(BakedHeight(instance), Is.LessThan(standing * 0.6f));
            // A dead creature cannot attack.
            creature.PlayAttack();
            if (prefabPath != CreaturePresentationBuilder.RabbitPrefab)
            {
                Assert.That(creature.Animator.GetBool(CreatureLocomotion.AttackParameter), Is.False);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ADespawnedRabbitFinishesItsFallUntilACorpseTakesOverOrTheTimeExpires(bool hasCorpse)
        {
            StandingHeight(CreaturePresentationBuilder.RabbitPrefab);
            instance.transform.position = new Vector3(8f, 0f, -64f);
            var position = instance.transform.position;
            var creature = instance.GetComponent<CreatureAnimator>();
            var model = creature.Animator;
            var host = new GameObject("Presentations");
            try
            {
                var presentations = host.AddComponent<WorldActorPresentationController>();
                creature.ShowLifeState(true);
                presentations.KeepFall("mob.rabbit", creature);
                DestroyInstance();
                presentations.ExpireFalls(Time.time + 1f);
                Assert.That(model != null, Is.True);
                Assert.That(model.transform.position, Is.EqualTo(position));
                Assert.That(model.GetComponentInParent<WorldActorView>(), Is.Null);
                Assert.That(presentations.TryTakeFall("mob.scorpion", position, out _), Is.False);
                if (hasCorpse)
                {
                    Assert.That(presentations.TryTakeFall("mob.rabbit", position, out var seconds), Is.True);
                    Assert.That(seconds, Is.GreaterThanOrEqualTo(0f));
                }
                else
                {
                    presentations.ExpireFalls(Time.time + WorldActorPresentationController.FallHandoverSeconds + 1f);
                }

                Assert.That(model == null, Is.True);
                Assert.That(presentations.TryTakeFall("mob.rabbit", position, out _), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [TestCase("corpse.mob.rabbit", "mob.rabbit")]
        [TestCase("corpse.mob.feral_wolf", "mob.feral_wolf")]
        [TestCase("corpse.mob.feral_alpha", "mob.feral_alpha")]
        [TestCase("corpse.mob.grey_wolf", "mob.grey_wolf")]
        [TestCase("corpse.mob.reef_crab", "mob.reef_crab")]
        [TestCase("corpse.mob.scorpion", "mob.scorpion")]
        [TestCase("corpse.mob", null)]
        [TestCase("corpse.mob.", null)]
        [TestCase("corpse.player", null)]
        [TestCase("", null)]
        [TestCase(null, null)]
        public void AMobCorpseShowsTheModelOfItsArchetype(string presentationKey, string archetype)
        {
            Assert.That(CorpsePresentationController.MobArchetypeOf(presentationKey), Is.EqualTo(archetype));
            if (archetype != null)
            {
                Assert.That(WorldActorCorpseRules.MobCorpsePresentationKeyFor(archetype), Is.EqualTo(presentationKey));
            }
        }

        // A corpse that arrives before the presentation registry has loaded waits for its model
        // instead of staying a capsule.
        [Test]
        public void AMobModelCountsAsLoadingUntilThePresentationRegistryLoads()
        {
            instance = new GameObject("WorldActorPresentations");
            var presentations = instance.AddComponent<WorldActorPresentationController>();

            Assert.That(presentations.TryGetArchetypePrefab("mob.feral_wolf", out var prefab, out var loading), Is.False);
            Assert.That(prefab, Is.Null);
            Assert.That(loading, Is.True);
        }

        private static AnimatorController Controller()
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(CreaturePresentationBuilder.WolfController);
            Assert.That(controller, Is.Not.Null);
            return controller;
        }

        private static System.Collections.Generic.Dictionary<string, AnimatorState> States(AnimatorStateMachine machine)
        {
            return machine.states.Select(child => child.state).ToDictionary(state => state.name);
        }

        private static AnimationClip Clip(Motion motion, string name, string modelPath = CreaturePresentationBuilder.WolfModel)
        {
            var clip = motion as AnimationClip;
            Assert.That(clip, Is.Not.Null, name);
            Assert.That(clip.name, Is.EqualTo(name));
            Assert.That(AssetDatabase.GetAssetPath(clip), Is.EqualTo(modelPath), name);
            Assert.That(clip.isHumanMotion, Is.False, name);
            return clip;
        }

        private static void AssertTransition(AnimatorState from, AnimatorState to, AnimatorConditionMode mode, string parameter)
        {
            var transition = from.transitions.Single(candidate => candidate.destinationState == to);
            Assert.That(transition.hasExitTime, Is.False, from.name + " to " + to.name);
            Assert.That(transition.hasFixedDuration, Is.True);
            var condition = transition.conditions.Single();
            Assert.That(condition.mode, Is.EqualTo(mode));
            Assert.That(condition.parameter, Is.EqualTo(parameter));
        }

        // The height of the creature of the prefab standing in Idle, which stays in instance.
        private float StandingHeight(string prefabPath)
        {
            DestroyInstance();
            instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
            var animator = instance.GetComponent<CreatureAnimator>().Animator;
            animator.Rebind();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.Update(0f);
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            return BakedHeight(instance);
        }

        private static float BakedHeight(GameObject creature)
        {
            var skin = creature.GetComponentInChildren<SkinnedMeshRenderer>();
            var mesh = new Mesh();
            try
            {
                skin.BakeMesh(mesh, true);
                var heights = mesh.vertices.Select(vertex => skin.transform.TransformPoint(vertex).y).ToArray();
                return heights.Max() - heights.Min();
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
