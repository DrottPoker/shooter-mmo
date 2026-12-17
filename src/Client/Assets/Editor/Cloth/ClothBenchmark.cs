using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Mmorpg.Client.Cloth;
using Mmorpg.Client.Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // Time only the shared world's read, solve and write jobs. Stagger the strides and keep
    // animation, dressing, capacity growth and shader work outside the timing interval.
    public static class ClothBenchmark
    {
        private const string Menu = "MMORPG/Tools/Art Pipeline/Benchmark Cloth";
        private const float Step = 1f / 60f;
        private const int Warmup = 60;
        private const int Frames = 180;

        [MenuItem(Menu, true)]
        private static bool CanRun() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(Menu)]
        private static void Measure() => UnityEngine.Debug.Log(Run());

        public static string Run()
        {
            if (!CanRun())
            {
                throw new InvalidOperationException("Run the cloth benchmark out of Play Mode.");
            }

            var scene = EditorSceneManager.NewPreviewScene();
            var shared = ClothChainSolver.SharesMeasuresOutOfPlay;
            try
            {
                ClothChainSolver.SharesMeasuresOutOfPlay = true;
                var text = new StringBuilder("ClothWorld.Step (ms), both garments, 60 Hz, " + Frames + " frames\n");
                var animators = new List<Animator>();
                using (var world = new ClothWorld(ClothChainSolver.Layout, 400))
                {
                    foreach (var count in new[] { 100, 200, 400 })
                    {
                        while (animators.Count < count)
                        {
                            var index = animators.Count;
                            var model = index % 2 == 0 ? "Male" : "Female";
                            var prefab = Load("Assets/Prefabs/Player/Human" + model + "Body.prefab");
                            var body = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                            var animator = body.GetComponent<Animator>();
                            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                            animator.Rebind();
                            animator.SetBool(HumanLocomotion.MovingParameter, true);
                            animator.SetFloat(HumanLocomotion.SpeedParameter, HumanLocomotion.JogSpeed);
                            animator.SetFloat(HumanLocomotion.RateParameter, 1f);
                            animator.Play(HumanLocomotion.LocomotionState, 0, index % 41 / 41f);
                            animator.Update(0f);
                            animators.Add(animator);
                            var solver = body.GetComponent<ClothChainSolver>();
                            solver.ShareWorld(world);
                            var robe = Load("Assets/Art/Models/Garments/Robe_" + model + ".fbx");
                            var cloak = Load("Assets/Art/Models/Garments/Cloak_" + model + ".fbx");
                            solver.Activate(ClothChainKind.Skirt, ClothProfile.Robe, robe);
                            solver.Activate(ClothChainKind.Cloak, ClothProfile.Cloak, cloak);
                            if (solver.SpringCost != 2)
                            {
                                throw new InvalidOperationException("Benchmark requires both skirt and cloak chains on " + model);
                            }

                            var near = (index + 1) * solver.SpringCost <= ClothChainScheduler.SpringBudget;
                            solver.ChooseDetail(near ? ClothDetail.Spring : ClothDetail.Pose);
                        }

                        var samples = new double[Frames];
                        for (var frame = -Warmup; frame < Frames; frame++)
                        {
                            foreach (var animator in animators)
                            {
                                animator.transform.position += Vector3.forward * (Step * HumanLocomotion.JogSpeed);
                                animator.Update(Step);
                            }

                            var start = Stopwatch.GetTimestamp();
                            world.Step(Step);
                            var elapsed = Stopwatch.GetTimestamp() - start;
                            if (frame >= 0)
                            {
                                samples[frame] = elapsed * 1000.0 / Stopwatch.Frequency;
                            }
                        }

                        Array.Sort(samples);
                        var p50 = samples[Frames / 2 - 1];
                        var p95 = samples[Frames * 95 / 100 - 1];
                        text.AppendLine(FormattableString.Invariant($"{count} bodies: p50 {p50:F3}, p95 {p95:F3}"));
                    }
                }

                return text.ToString();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                ClothChainSolver.SharesMeasuresOutOfPlay = shared;
                if (!shared)
                {
                    ClothChainSolver.ForgetSharedMeasures();
                }
            }
        }

        private static GameObject Load(string path) =>
            AssetDatabase.LoadAssetAtPath<GameObject>(path) ?? throw new InvalidOperationException("Missing " + path);
    }
}
