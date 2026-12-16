using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mmorpg.Client.Gameplay;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // Builds the presentations of the creatures with clips of their own from their exported models,
    // after CreatureLocomotion: each model's Animator controller, with Idle, Locomotion (Walk and
    // Run blended by Speed at the playback rate LocomotionRate), Attack on the Attack trigger, and
    // Death while Dead. A creature can have one gait, and only creatures with an attack
    // clip get an Attack state. Also builds the world actor prefabs, such as the Frostwolf's and the
    // larger, darker Frostwolf Alpha's. The prefabs keep their assets, so the presentation registry and
    // Addressables keep naming them. A build writes a controller or a prefab only when it differs
    // from what the build makes, so building again without a change rewrites nothing. Run MMORPG >
    // Tools > Art Pipeline > Build Creature Presentations after an export of a creature changes its
    // clips.
    public static class CreaturePresentationBuilder
    {
        public const string MenuPath = "MMORPG/Tools/Art Pipeline/Build Creature Presentations";
        public const string WolfModel = "Assets/Art/Models/Creatures/Wolf.fbx";
        public const string WolfController = "Assets/Art/Animation/WolfLocomotion.controller";
        public const string FeralWolfPrefab = "Assets/Prefabs/WorldActors/Mob_FeralWolf.prefab";
        public const string FeralAlphaPrefab = "Assets/Prefabs/WorldActors/Mob_FeralAlpha.prefab";
        public const string GreyWolfPrefab = "Assets/Prefabs/WorldActors/Mob_GreyWolf.prefab";
        public const string CrabModel = "Assets/Art/Models/Creatures/Crab.fbx";
        public const string CrabController = "Assets/Art/Animation/CrabLocomotion.controller";
        public const string CrabPrefab = "Assets/Prefabs/WorldActors/Mob_ReefCrab.prefab";
        public const string ScorpionModel = "Assets/Art/Models/Creatures/Scorpion.fbx";
        public const string ScorpionController = "Assets/Art/Animation/ScorpionLocomotion.controller";
        public const string ScorpionPrefab = "Assets/Prefabs/WorldActors/Mob_Scorpion.prefab";
        public const string RabbitModel = "Assets/Art/Models/Creatures/Rabbit.fbx";
        public const string RabbitController = "Assets/Art/Animation/RabbitLocomotion.controller";
        public const string RabbitPrefab = "Assets/Prefabs/WorldActors/Mob_Rabbit.prefab";
        public const float FeralAlphaScale = 1.3f;
        public const float ScorpionScale = 1.15f;
        private static readonly Color FeralAlphaTint = new Color(0.58f, 0.55f, 0.56f, 1f);
        // The model's child in every creature prefab.
        public const string ModelName = "Model";

        // Speeds in meters per second at each model's authored scale.
        public const float WolfWalkSpeed = 1.4f;
        public const float WolfRunSpeed = 4.5f;
        public const float CrabPatrolSpeed = 0.8f;
        public const float CrabRunSpeed = 2.4f;
        public const float ScorpionWalkSpeed = 0.8f;
        public const float ScorpionRunSpeed = 2.4f;
        public const float RabbitPatrolSpeed = 1f;
        public const float RabbitHopSpeed = 2f;

        [MenuItem(MenuPath)]
        public static void BuildMenu()
        {
            Build();
            Debug.Log("Built the creature presentations.");
        }

        // For a batch-mode Unity: -executeMethod Mmorpg.Client.Editor.CreaturePresentationBuilder.Build
        public static void Build()
        {
            ArtMaterialCreator.CreateMissingMaterials();
            BuildCreature(WolfModel, WolfController, WolfWalkSpeed, WolfRunSpeed,
                (FeralWolfPrefab, 1f), (GreyWolfPrefab, 1f), (FeralAlphaPrefab, FeralAlphaScale));
            BuildCreature(CrabModel, CrabController, CrabPatrolSpeed, CrabRunSpeed, (CrabPrefab, 1f));
            BuildCreature(ScorpionModel, ScorpionController, ScorpionWalkSpeed, ScorpionRunSpeed,
                (ScorpionPrefab, ScorpionScale));
            BuildCreature(RabbitModel, RabbitController, RabbitPatrolSpeed, RabbitHopSpeed,
                (RabbitPrefab, 1f));
            AssetDatabase.SaveAssets();
        }

        private static void BuildCreature(
            string model, string controllerPath, float walk, float run,
            params (string Path, float Scale)[] prefabs)
        {
            var controller = BuildController(model, controllerPath, walk, run);
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(model)
                .GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .SelectMany(renderer => renderer.sharedMaterials).Distinct().Single();
            foreach (var prefab in prefabs)
            {
                var material = Appearance(prefab.Path, source);
                BuildPrefab(prefab.Path, model, controller, prefab.Scale, material, walk, run);
            }
        }

        public static AnimationClip Clip(string modelPath, string name)
        {
            var clip = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<AnimationClip>()
                .FirstOrDefault(candidate => candidate.name == name);
            if (clip == null)
            {
                throw new InvalidOperationException(modelPath + " has no clip " + name + "; export the creature first.");
            }

            return clip;
        }

        // The controller at the path, built again only when it differs from the one the model's clips
        // make, so the prefabs keep naming the same asset.
        public static AnimatorController BuildController(string modelPath, string controllerPath, float walkSpeed, float runSpeed)
        {
            var existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (existing != null)
            {
                var wanted = new AnimatorController();
                try
                {
                    wanted.AddLayer("Base Layer");
                    Fill(wanted, modelPath, walkSpeed, runSpeed, false);
                    if (Describe(existing) == Describe(wanted))
                    {
                        return existing;
                    }
                }
                finally
                {
                    DestroyInMemory(wanted);
                }
            }

            AssetDatabase.DeleteAsset(controllerPath);
            var controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
            Fill(controller, modelPath, walkSpeed, runSpeed, true);
            EditorUtility.SetDirty(controller);
            return controller;
        }

        // Everything a build sets on a controller, in a fixed order, so two controllers compare as
        // text: the parameters, and per layer its default state, its states with their motions and
        // speeds, and every transition with its timing and conditions.
        public static string Describe(AnimatorController controller)
        {
            var text = new StringBuilder();
            foreach (var parameter in controller.parameters)
            {
                text.Append("parameter ").Append(parameter.name).Append(' ').Append(parameter.type).Append(' ')
                    .Append(parameter.defaultFloat).Append(' ').Append(parameter.defaultBool).Append(' ').Append(parameter.defaultInt).Append('\n');
            }

            foreach (var layer in controller.layers)
            {
                var machine = layer.stateMachine;
                text.Append("layer ").Append(layer.name).Append(" default ").Append(machine.defaultState != null ? machine.defaultState.name : "-").Append('\n');
                foreach (var state in machine.states.Select(child => child.state).OrderBy(state => state.name, StringComparer.Ordinal))
                {
                    text.Append("state ").Append(state.name).Append(' ').Append(Describe(state.motion)).Append(" speed ").Append(state.speed)
                        .Append(' ').Append(state.speedParameterActive ? state.speedParameter : "-").Append('\n');
                    foreach (var transition in state.transitions)
                    {
                        Describe(text, state.name, transition);
                    }
                }

                foreach (var transition in machine.anyStateTransitions)
                {
                    Describe(text, "Any State", transition);
                }
            }

            return text.ToString();
        }

        private static string Describe(Motion motion)
        {
            if (motion is BlendTree tree)
            {
                return "tree " + tree.blendType + " " + tree.blendParameter + " ("
                    + string.Join(", ", tree.children.Select(child => Describe(child.motion) + " at " + child.threshold + " x" + child.timeScale)) + ")";
            }

            return motion != null ? AssetDatabase.GetAssetPath(motion) + "#" + motion.name : "-";
        }

        private static void Describe(StringBuilder text, string from, AnimatorStateTransition transition)
        {
            text.Append("transition ").Append(from).Append(" -> ").Append(transition.destinationState != null ? transition.destinationState.name : "-")
                .Append(" exit ").Append(transition.hasExitTime).Append(' ').Append(transition.exitTime)
                .Append(" fade ").Append(transition.hasFixedDuration).Append(' ').Append(transition.duration)
                .Append(" self ").Append(transition.canTransitionToSelf)
                .Append(" if ").Append(string.Join(" and ", transition.conditions.Select(condition => condition.mode + " " + condition.parameter + " " + condition.threshold)))
                .Append('\n');
        }

        // Destroys a controller made only to compare, with every object of its own.
        private static void DestroyInMemory(AnimatorController controller)
        {
            var owned = new List<UnityEngine.Object>();
            foreach (var layer in controller.layers)
            {
                var machine = layer.stateMachine;
                owned.Add(machine);
                owned.AddRange(machine.anyStateTransitions);
                foreach (var state in machine.states.Select(child => child.state))
                {
                    owned.Add(state);
                    owned.AddRange(state.transitions);
                    if (state.motion is BlendTree tree)
                    {
                        owned.Add(tree);
                    }
                }
            }

            owned.Add(controller);
            foreach (var item in owned.Where(item => item != null))
            {
                UnityEngine.Object.DestroyImmediate(item);
            }
        }

        // A persistent controller keeps its blend trees as sub-assets.
        private static BlendTree Blend(AnimatorController controller, bool persistent, string state, string parameter)
        {
            var tree = new BlendTree
            {
                name = state,
                blendType = BlendTreeType.Simple1D,
                blendParameter = parameter,
                useAutomaticThresholds = false,
                hideFlags = HideFlags.HideInHierarchy,
            };
            if (persistent)
            {
                AssetDatabase.AddObjectToAsset(tree, controller);
            }

            return tree;
        }

        private static void Fill(AnimatorController controller, string modelPath, float walkSpeed, float runSpeed, bool persistent)
        {
            var clips = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<AnimationClip>().ToArray();
            var walkClip = clips.SingleOrDefault(clip => clip.name == CreatureLocomotion.WalkClip);
            var strikeClip = clips.SingleOrDefault(clip => clip.name == CreatureLocomotion.AttackClip);
            if (walkClip != null)
            {
                controller.AddParameter(CreatureLocomotion.SpeedParameter, AnimatorControllerParameterType.Float);
            }

            controller.AddParameter(CreatureLocomotion.MovingParameter, AnimatorControllerParameterType.Bool);
            controller.AddParameter(new AnimatorControllerParameter
            {
                name = CreatureLocomotion.RateParameter,
                type = AnimatorControllerParameterType.Float,
                defaultFloat = 1f,
            });
            if (strikeClip != null)
            {
                controller.AddParameter(CreatureLocomotion.AttackParameter, AnimatorControllerParameterType.Trigger);
            }

            controller.AddParameter(CreatureLocomotion.DeadParameter, AnimatorControllerParameterType.Bool);

            var machine = controller.layers[0].stateMachine;
            var idle = machine.AddState(CreatureLocomotion.IdleState, new Vector3(300f, 0f));
            idle.motion = Clip(modelPath, CreatureLocomotion.IdleClip);
            machine.defaultState = idle;

            Motion motion = clips.SingleOrDefault(clip => clip.name == CreatureLocomotion.HopClip)
                ?? Clip(modelPath, CreatureLocomotion.RunClip);
            if (walkClip != null)
            {
                var tree = Blend(controller, persistent, CreatureLocomotion.LocomotionState, CreatureLocomotion.SpeedParameter);
                tree.AddChild(walkClip, walkSpeed);
                tree.AddChild(motion, runSpeed);
                motion = tree;
            }

            var locomotion = machine.AddState(CreatureLocomotion.LocomotionState, new Vector3(300f, 100f));
            locomotion.motion = motion;
            locomotion.speedParameter = CreatureLocomotion.RateParameter;
            locomotion.speedParameterActive = true;

            AnimatorState attack = null;
            if (strikeClip != null)
            {
                attack = machine.AddState(CreatureLocomotion.AttackState, new Vector3(600f, 50f));
                attack.motion = strikeClip;
                var alternate = clips.SingleOrDefault(clip => clip.name == CreatureLocomotion.AlternateAttackClip);
                if (alternate != null)
                {
                    controller.AddParameter(CreatureLocomotion.AttackVariantParameter, AnimatorControllerParameterType.Float);
                    var attacks = Blend(controller, persistent, attack.name, CreatureLocomotion.AttackVariantParameter);
                    attacks.AddChild(attack.motion, 0f);
                    attacks.AddChild(alternate, 1f);
                    attack.motion = attacks;
                }
            }

            var death = machine.AddState(CreatureLocomotion.DeathState, new Vector3(600f, 200f));
            death.motion = Clip(modelPath, CreatureLocomotion.DeathClip);

            var walk = idle.AddTransition(locomotion);
            Configure(walk, 0.15f);
            walk.AddCondition(AnimatorConditionMode.If, 0f, CreatureLocomotion.MovingParameter);
            var stop = locomotion.AddTransition(idle);
            Configure(stop, 0.2f);
            stop.AddCondition(AnimatorConditionMode.IfNot, 0f, CreatureLocomotion.MovingParameter);

            if (attack != null)
            {
                // An attack plays over whatever the creature does and goes back to it at its end.
                var strike = machine.AddAnyStateTransition(attack);
                Configure(strike, CreatureLocomotion.AttackCrossfadeSeconds);
                strike.canTransitionToSelf = false;
                strike.AddCondition(AnimatorConditionMode.If, 0f, CreatureLocomotion.AttackParameter);
                strike.AddCondition(AnimatorConditionMode.IfNot, 0f, CreatureLocomotion.DeadParameter);
                foreach (var (target, moving) in new[] { (locomotion, true), (idle, false) })
                {
                    var back = attack.AddTransition(target);
                    back.hasExitTime = true;
                    back.exitTime = 0.85f;
                    back.hasFixedDuration = true;
                    back.duration = 0.15f;
                    back.AddCondition(moving ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f,
                        CreatureLocomotion.MovingParameter);
                }
            }

            // Death holds its last pose, the creature lying on the ground, until it lives again.
            var fall = machine.AddAnyStateTransition(death);
            Configure(fall, CreatureLocomotion.DeathCrossfadeSeconds);
            fall.canTransitionToSelf = false;
            fall.AddCondition(AnimatorConditionMode.If, 0f, CreatureLocomotion.DeadParameter);
            var rise = death.AddTransition(idle);
            Configure(rise, 0.2f);
            rise.AddCondition(AnimatorConditionMode.IfNot, 0f, CreatureLocomotion.DeadParameter);
        }

        private static void Configure(AnimatorStateTransition transition, float seconds)
        {
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = seconds;
        }

        public static string AppearancePath(string prefabPath)
        {
            return "Assets/Art/Materials/WorldActors/M_" + Path.GetFileNameWithoutExtension(prefabPath) + ".mat";
        }

        // Each presentation inherits the model's material. The artist owns the texture and tint
        // overrides on the variant, so a rebuild must never copy the parent over an existing look.
        private static Material Appearance(string prefabPath, Material source)
        {
            var path = AppearancePath(prefabPath);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (source == null)
            {
                throw new InvalidOperationException("Import the model material before building " + prefabPath);
            }

            if (material != null)
            {
                if (material.parent != source)
                {
                    throw new InvalidOperationException(path + " must be a Material Variant of " + source.name);
                }

                return material;
            }

            material = CreateAppearance(prefabPath, source);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        internal static Material CreateAppearance(string prefabPath, Material source)
        {
            var material = new Material(source) { parent = source, name = "M_" + Path.GetFileNameWithoutExtension(prefabPath) };
            if (prefabPath == FeralAlphaPrefab)
            {
                material.SetColor("_BaseColor", FeralAlphaTint);
            }

            return material;
        }

        // The prefab shows the model at its scale below the actor's root, which keeps its own scale
        // so the actor's interaction bounds stay in meters.
        public static void BuildPrefab(
            string prefabPath,
            string modelPath,
            RuntimeAnimatorController controller,
            float scale,
            Material material,
            float walkSpeed,
            float runSpeed)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                if (Shows(root, modelPath, controller, scale, material, walkSpeed, runSpeed))
                {
                    return;
                }

                foreach (var component in root.GetComponents<Component>()
                             .Where(component => component is MeshFilter || component is Renderer || component is Collider))
                {
                    UnityEngine.Object.DestroyImmediate(component);
                }

                foreach (Transform child in root.transform.Cast<Transform>().ToArray())
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                }

                var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(modelPath), root.transform);
                model.name = ModelName;
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                model.transform.localScale = Vector3.one * scale;
                var animator = model.GetComponent<Animator>();
                if (animator == null)
                {
                    animator = model.AddComponent<Animator>();
                }

                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                if (material != null)
                {
                    foreach (var renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
                    }
                }

                var creature = root.GetComponent<CreatureAnimator>();
                if (creature == null)
                {
                    creature = root.AddComponent<CreatureAnimator>();
                }

                creature.Bind(animator, walkSpeed, runSpeed, modelPath == CrabModel);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // Whether a prefab already shows the model as BuildPrefab makes it: its only child, at that
        // scale, with the controller, in the material or else the model's own, bound to its
        // creature, and no mesh or collider of the root's own.
        private static bool Shows(
            GameObject root, string modelPath, RuntimeAnimatorController controller,
            float scale, Material material, float walkSpeed, float runSpeed)
        {
            if (root.transform.childCount != 1
                || root.GetComponents<Component>().Any(component => component is MeshFilter || component is Renderer || component is Collider))
            {
                return false;
            }

            var model = root.transform.GetChild(0);
            var animator = model.GetComponent<Animator>();
            var creature = root.GetComponent<CreatureAnimator>();
            return model.name == ModelName
                && PrefabUtility.GetCorrespondingObjectFromSource(model.gameObject) == AssetDatabase.LoadAssetAtPath<GameObject>(modelPath)
                && model.localPosition == Vector3.zero
                && model.localRotation == Quaternion.identity
                && model.localScale == Vector3.one * scale
                && animator != null
                && animator.runtimeAnimatorController == controller
                && !animator.applyRootMotion
                && animator.cullingMode == AnimatorCullingMode.CullUpdateTransforms
                && model.GetComponentsInChildren<SkinnedMeshRenderer>(true).All(renderer => renderer.sharedMaterials.SequenceEqual(
                    material != null
                        ? Enumerable.Repeat(material, renderer.sharedMaterials.Length)
                        : PrefabUtility.GetCorrespondingObjectFromSource(renderer).sharedMaterials))
                && creature != null
                && creature.Animator == animator
                && creature.WalkSpeed == walkSpeed
                && creature.RunSpeed == runSpeed
                && creature.FollowsGround == (modelPath == CrabModel);
        }
    }
}
