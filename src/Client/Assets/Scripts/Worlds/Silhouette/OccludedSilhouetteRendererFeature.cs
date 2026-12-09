using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Mmorpg.Client.Worlds
{
    // Draws a dark silhouette of the marked renderers, the local player's character, where
    // something hides them, after the opaque objects and the sky and before the water. It draws
    // them twice with the shader Hidden/Mmorpg/OccludedSilhouette in place of their own, which
    // keeps each material's base map, color, cutoff, and alpha clip: the Mark pass sets stencil bit
    // 64 where they are visible, and the Silhouette pass draws one flat color where they are hidden
    // and the bit is not set, once per pixel. Every renderer of the project carries it. See
    // docs/UNITY_CLIENT_ARCHITECTURE.md, Occluded Character Silhouette.
    public sealed class OccludedSilhouetteRendererFeature : ScriptableRendererFeature
    {
        public const string ShaderName = "Hidden/Mmorpg/OccludedSilhouette";
        public const string ColorPropertyName = "_OccludedSilhouetteColor";
        public const int MarkPassIndex = 0;
        public const int SilhouettePassIndex = 1;

        public static readonly Color DefaultColor = new Color(0.03f, 0.04f, 0.06f, 0.6f);

        [SerializeField] private Shader shader;
        [SerializeField] private Color color = DefaultColor;

        private SilhouettePass pass;

        public Shader Shader
        {
            get { return shader; }
            set { shader = value; }
        }

        public Color Color
        {
            get { return color; }
        }

        public override void Create()
        {
            pass = new SilhouettePass
            {
                renderPassEvent = RenderPassEvent.AfterRenderingSkybox
            };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            // Only the views of the World draw it. A preview stage, such as the character select's,
            // draws a body of its own that is never marked, so it needs no exception.
            var cameraType = renderingData.cameraData.cameraType;
            if (shader == null || (cameraType != CameraType.Game && cameraType != CameraType.SceneView))
            {
                return;
            }

            pass.Setup(shader, color);
            renderer.EnqueuePass(pass);
        }

        private sealed class SilhouettePass : ScriptableRenderPass
        {
            private static readonly int ColorId = Shader.PropertyToID(ColorPropertyName);

            // The passes of the materials the characters draw with, as URP's Render Objects feature
            // names them; the shader drawn in their place is this feature's.
            private readonly List<ShaderTagId> shaderTags = new List<ShaderTagId>
            {
                new ShaderTagId("UniversalForward"),
                new ShaderTagId("UniversalForwardOnly"),
                new ShaderTagId("SRPDefaultUnlit"),
            };

            private Shader shader;
            private Color color;

            public SilhouettePass()
            {
                profilingSampler = new ProfilingSampler("Occluded Silhouette");
            }

            public void Setup(Shader silhouetteShader, Color silhouetteColor)
            {
                shader = silhouetteShader;
                color = silhouetteColor;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var rendering = frameData.Get<UniversalRenderingData>();
                var camera = frameData.Get<UniversalCameraData>();
                var lights = frameData.Get<UniversalLightData>();
                var filtering = new FilteringSettings(RenderQueueRange.all, renderingLayerMask: OccludedSilhouette.RenderingLayer);
                var marks = renderGraph.CreateRendererList(new RendererListParams(
                    rendering.cullResults, Drawing(rendering, camera, lights, MarkPassIndex), filtering));
                var silhouettes = renderGraph.CreateRendererList(new RendererListParams(
                    rendering.cullResults, Drawing(rendering, camera, lights, SilhouettePassIndex), filtering));

                using (var builder = renderGraph.AddRasterRenderPass<PassData>("Occluded Silhouette", out var data, profilingSampler))
                {
                    data.Marks = marks;
                    data.Silhouettes = silhouettes;
                    data.Color = color;
                    builder.UseRendererList(marks);
                    builder.UseRendererList(silhouettes);
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.Write);
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (PassData passData, RasterGraphContext context) =>
                    {
                        context.cmd.SetGlobalColor(ColorId, passData.Color);
                        context.cmd.DrawRendererList(passData.Marks);
                        context.cmd.DrawRendererList(passData.Silhouettes);
                    });
                }
            }

            private DrawingSettings Drawing(UniversalRenderingData rendering, UniversalCameraData camera,
                UniversalLightData lights, int passIndex)
            {
                var drawing = RenderingUtils.CreateDrawingSettings(shaderTags, rendering, camera, lights,
                    SortingCriteria.CommonOpaque);
                drawing.overrideShader = shader;
                drawing.overrideShaderPassIndex = passIndex;
                return drawing;
            }

            private sealed class PassData
            {
                public RendererListHandle Marks;
                public RendererListHandle Silhouettes;
                public Color Color;
            }
        }
    }
}
