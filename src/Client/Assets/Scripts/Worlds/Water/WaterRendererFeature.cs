using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Mmorpg.Client.Worlds
{
    // Draws the water surfaces before the other transparent objects, then copies the camera's
    // color with the water in it to _WaterSceneColorTexture, so what draws after the water, such
    // as a waterfall, shows the water behind it instead of only the ground below. Every renderer
    // of the project carries it: the water shader's pass has a light mode that only this
    // feature draws, so without it no water surface shows.
    public sealed class WaterRendererFeature : ScriptableRendererFeature
    {
        public const string SurfaceLightMode = "MmorpgWaterSurface";
        public const string DepthLightMode = "MmorpgWaterDepth";
        public const string SceneColorTextureName = "_WaterSceneColorTexture";

        [SerializeField] private bool reflectScene;
        private WaterSurfacesPass pass;

        public override void Create()
        {
            pass = new WaterSurfacesPass(reflectScene)
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents
            };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            renderer.EnqueuePass(pass);
        }

        private sealed class WaterSurfacesPass : ScriptableRenderPass
        {
            private static readonly ShaderTagId SurfaceTag = new ShaderTagId(SurfaceLightMode);
            private static readonly ShaderTagId FallTag = new ShaderTagId("MmorpgReflectedFall");
            private static readonly int FallsId = Shader.PropertyToID("_WaterReflectedFalls");
            private static readonly ShaderTagId DepthTag = new ShaderTagId(DepthLightMode);
            private static readonly int NearestDepthId = Shader.PropertyToID("_WaterNearestDepth");
            private static readonly int ReflectSceneId = Shader.PropertyToID("_WaterReflectScene");
            private static readonly int SceneColorId = Shader.PropertyToID(SceneColorTextureName);
            private readonly bool reflectScene;

            public WaterSurfacesPass(bool reflectScene)
            {
                this.reflectScene = reflectScene;
                profilingSampler = new ProfilingSampler("Water Surfaces");
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var rendering = frameData.Get<UniversalRenderingData>();
                var camera = frameData.Get<UniversalCameraData>();
                var lights = frameData.Get<UniversalLightData>();

                // Object centers cannot order intersecting sheets. Find the frontmost water
                // per pixel without hiding anything behind it from the transparent passes.
                var drawing = RenderingUtils.CreateDrawingSettings(
                    DepthTag,
                    rendering,
                    camera,
                    lights,
                    SortingCriteria.CommonOpaque);
                var filtering = new FilteringSettings(RenderQueueRange.transparent);
                var depths = renderGraph.CreateRendererList(
                    new RendererListParams(rendering.cullResults, drawing, filtering));
                var depth = renderGraph.GetTextureDesc(resources.activeColorTexture);
                depth.name = "Nearest Water Depth";
                depth.format = GraphicsFormatUtility.GetDepthStencilFormat(24, 0);
                depth.msaaSamples = MSAASamples.None;
                depth.bindTextureMS = false;
                depth.clearBuffer = true;
                var nearest = renderGraph.CreateTexture(depth);
                using (var builder = renderGraph.AddRasterRenderPass<PassData>("Nearest Water", out var data))
                {
                    data.Surfaces = depths;
                    builder.UseRendererList(depths);
                    builder.SetRenderAttachmentDepth(nearest, AccessFlags.Write);
                    builder.SetGlobalTextureAfterPass(nearest, NearestDepthId);
                    builder.SetRenderFunc(static (PassData passData, RasterGraphContext context) =>
                        context.cmd.DrawRendererList(passData.Surfaces));
                }

                // The normal transparent pass needs the finished pool behind it. Supply the
                // reflection with just the falling water first, without refracting that pool.
                if (reflectScene)
                {
                    drawing.SetShaderPassName(0, FallTag);
                    var falls = renderGraph.CreateRendererList(
                        new RendererListParams(rendering.cullResults, drawing, filtering));
                    RecordFalls(renderGraph, camera, falls);
                }

                drawing.SetShaderPassName(0, SurfaceTag);
                var surfaces = renderGraph.CreateRendererList(
                    new RendererListParams(rendering.cullResults, drawing, filtering));

                using (var builder = renderGraph.AddRasterRenderPass<PassData>("Water Surfaces", out var data, profilingSampler))
                {
                    data.Surfaces = surfaces;
                    data.ReflectScene = reflectScene;
                    builder.AllowGlobalStateModification(true);
                    builder.UseRendererList(surfaces);
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.Write);
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);

                    // The water reads the camera's depth and opaque textures and the sun's shadows.
                    builder.UseAllGlobalTextures(true);
                    builder.SetRenderFunc(static (PassData passData, RasterGraphContext context) =>
                    {
                        context.cmd.SetGlobalFloat(ReflectSceneId, passData.ReflectScene ? 1f : 0f);
                        context.cmd.DrawRendererList(passData.Surfaces);
                    });
                }

                var description = renderGraph.GetTextureDesc(resources.activeColorTexture);
                description.name = SceneColorTextureName;
                description.msaaSamples = MSAASamples.None;
                description.clearBuffer = false;
                var sceneColor = renderGraph.CreateTexture(description);
                using (var builder = renderGraph.AddBlitPass(
                    resources.activeColorTexture,
                    sceneColor,
                    Vector2.one,
                    Vector2.zero,
                    returnBuilder: true,
                    passName: "Copy Water Scene Color"))
                {
                    builder.SetGlobalTextureAfterPass(sceneColor, SceneColorId);
                }
            }

            private static void RecordFalls(RenderGraph graph, UniversalCameraData camera, RendererListHandle falls)
            {
                var target = camera.cameraTargetDescriptor;
                var desc = new TextureDesc(Mathf.Max(1, target.width / 2), Mathf.Max(1, target.height / 2))
                {
                    name = "Waterfall Color And Distance",
                    format = GraphicsFormat.R16G16B16A16_SFloat,
                    clearBuffer = true,
                    clearColor = Color.clear,
                    dimension = target.dimension,
                    slices = target.volumeDepth
                };
                var color = graph.CreateTexture(desc);
                desc.name = "Waterfall Depth";
                desc.format = GraphicsFormat.D16_UNorm;
                using (var builder = graph.AddRasterRenderPass<PassData>("Reflected Waterfalls", out var data))
                {
                    data.Surfaces = falls;
                    builder.UseRendererList(falls);
                    builder.SetRenderAttachment(color, 0, AccessFlags.Write);
                    builder.SetRenderAttachmentDepth(builder.CreateTransientTexture(desc), AccessFlags.Write);
                    builder.UseAllGlobalTextures(true);
                    builder.SetGlobalTextureAfterPass(color, FallsId);
                    builder.SetRenderFunc(static (PassData passData, RasterGraphContext context) =>
                        context.cmd.DrawRendererList(passData.Surfaces));
                }
            }

            private sealed class PassData
            {
                public RendererListHandle Surfaces;
                public bool ReflectScene;
            }
        }
    }
}
