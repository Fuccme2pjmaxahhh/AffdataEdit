using System.Collections.Generic;
using Arcade.Gameplay;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Arcade.Util.Rendering
{
    // Replaces the renderer asset's transparent pass (its transparent layer mask is zero).
    // Indirect mesh draws have no effective SortingGroup, so interleave them explicitly
    // with the existing track, editor guides and effects in sorting-layer order.
    public sealed class NoteLayerRendering : ScriptableRendererFeature
    {
        private LayerPass pass;
        public override void Create()
        {
            pass = new LayerPass { renderPassEvent = RenderPassEvent.BeforeRenderingTransparents };
#if UNITY_EDITOR
            UnityEditor.EditorApplication.projectChanged -= InvalidateLayers;
            UnityEditor.EditorApplication.projectChanged += InvalidateLayers;
#endif
        }
#if UNITY_EDITOR
        private void InvalidateLayers() => pass?.InvalidateLayers();
        protected override void Dispose(bool disposing)
        {
            UnityEditor.EditorApplication.projectChanged -= InvalidateLayers;
            base.Dispose(disposing);
        }
#endif
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData) => renderer.EnqueuePass(pass);

        private sealed class LayerPass : ScriptableRenderPass
        {
            // Sorting layers are project settings, fixed for the lifetime of a player.
            private (int value, string passName, bool isArcTap)[] layers;
            public void InvalidateLayers() => layers = null;
            private void CacheLayers()
            {
                var source = SortingLayer.layers;
                layers = new (int, string, bool)[source.Length];
                for (int i = 0; i < source.Length; i++)
                {
                    string name = source[i].name;
                    layers[i] = (source[i].value, "Transparent " + name, name == "ArcTap");
                }
            }
            private readonly List<ShaderTagId> tags = new List<ShaderTagId> {
                new ShaderTagId("SRPDefaultUnlit"), new ShaderTagId("UniversalForward"), new ShaderTagId("UniversalForwardOnly") };
            private sealed class PassData
            {
                public RendererListHandle Renderers;
                public RendererListHandle SkyLine, SkyLabel;
                public int LineDraw, LabelDraw;
                public bool InterleaveSky;
                public Camera Camera;
                public int Layer;
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer context)
            {
                var resources = context.Get<UniversalResourceData>();
                var camera = context.Get<UniversalCameraData>();
                var rendering = context.Get<UniversalRenderingData>();
                var lights = context.Get<UniversalLightData>();
                var settings = RenderingUtils.CreateDrawingSettings(tags, rendering, camera, lights, SortingCriteria.CommonTransparent);
                if (layers == null) CacheLayers();
                foreach (var layer in layers)
                {
                    var filter = new FilteringSettings(RenderQueueRange.transparent, -1) {
                        sortingLayerRange = new SortingLayerRange((short)layer.value, (short)layer.value) };
                    using (var builder = graph.AddRasterRenderPass<PassData>(layer.passName, out var data))
                    {
                        data.InterleaveSky = layer.isArcTap &&
                            ArcNoteRenderer.TryGetSkyInputDraws(camera.camera, out data.LineDraw, out data.LabelDraw);
                        if (data.InterleaveSky)
                        {
                            // The scene's SkyInputLine and SkyInputLabel rendering-layer bits.
                            const uint lineMask = 1u << 2, labelMask = 1u << 3;
                            bool sameSlot = data.LineDraw == data.LabelDraw;
                            filter.renderingLayerMask = sameSlot ? lineMask | labelMask : lineMask;
                            data.SkyLine = graph.CreateRendererList(new RendererListParams(rendering.cullResults, settings, filter));
                            builder.UseRendererList(data.SkyLine);
                            if (!sameSlot)
                            {
                                filter.renderingLayerMask = labelMask;
                                data.SkyLabel = graph.CreateRendererList(new RendererListParams(rendering.cullResults, settings, filter));
                                builder.UseRendererList(data.SkyLabel);
                            }
                            filter.renderingLayerMask = ~(lineMask | labelMask);
                        }
                        data.Renderers = graph.CreateRendererList(new RendererListParams(rendering.cullResults, settings, filter));
                        data.Camera = camera.camera; data.Layer = layer.value;
                        builder.UseRendererList(data.Renderers);
                        // A layer can contain only indirect notes and an empty renderer list.
                        builder.AllowPassCulling(false);
                        builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                        builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                        builder.SetRenderFunc((PassData passData, RasterGraphContext graphContext) => {
                            graphContext.cmd.DrawRendererList(passData.Renderers);
                            var cmd = graphContext.cmd;
                            if (passData.InterleaveSky)
                            {
                                ArcNoteRenderer.DrawLayer(cmd, passData.Camera, passData.Layer, 0, passData.LineDraw);
                                cmd.DrawRendererList(passData.SkyLine);
                                if (passData.LineDraw != passData.LabelDraw)
                                {
                                    ArcNoteRenderer.DrawLayer(cmd, passData.Camera, passData.Layer, passData.LineDraw, passData.LabelDraw);
                                    cmd.DrawRendererList(passData.SkyLabel);
                                }
                                ArcNoteRenderer.DrawLayer(cmd, passData.Camera, passData.Layer, passData.LabelDraw);
                            }
                            else ArcNoteRenderer.DrawLayer(cmd, passData.Camera, passData.Layer);
                        });
                    }
                }
            }
        }
    }
}
