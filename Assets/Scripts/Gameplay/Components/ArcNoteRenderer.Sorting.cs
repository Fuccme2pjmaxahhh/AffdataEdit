using System;
using System.Collections.Generic;
using Affdata.Core.Chart;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace Arcade.Gameplay
{
    public sealed partial class ArcNoteRenderer
    {
        private enum ArcSortGroup : byte { Default, Body, TapShadow, Connection }

        private struct SortKey
        {
            public int Index, LayerValue, Order, Queue, ArcKey;
            public ArcSortGroup ArcGroup;
            public bool Culled, DistanceOrdered;
            public float Distance, PrimaryDistance;
        }
        private SortKey[] sortKeys = Array.Empty<SortKey>();
        private NativeArray<SortKey> nativeSortKeys;
        private int skyLineDraw = -1, skyLabelDraw = -1;

        // Keep the two native sprites (including their skin and pulse) between the
        // same sorted notes as if they had been submitted to the indirect list.
        private int SkyInputSlot(SpriteRenderer sprite, int layerValue)
        {
            Vector3 offset = sprite.bounds.center - cameraPosition;
            var key = new SortKey {
                Index = -1, LayerValue = layerValue, Order = sprite.sortingOrder,
                Queue = sprite.sharedMaterial.renderQueue,
                Distance = orthographic ? Vector3.Dot(offset, cameraForward) : offset.sqrMagnitude
            };
            int first = 0, end = visibleItemCount;
            var comparer = new SortComparer();
            while (first < end)
            {
                int middle = first + (end - first) / 2;
                if (comparer.Compare(sortKeys[middle], key) < 0) first = middle + 1;
                else end = middle;
            }
            return first;
        }

        internal static bool TryGetSkyInputDraws(Camera camera, out int line, out int label)
        {
            var owner = Instance;
            line = label = -1;
            if (!owner || owner.frame != Time.frameCount || owner.cameraForFrame != camera) return false;
            line = owner.skyLineDraw;
            label = owner.skyLabelDraw;
            return line >= 0 && label >= line;
        }

        private void EnsureSortCapacity(int count)
        {
            if (sortKeys.Length >= count) return;
            int capacity = Math.Max(256, sortKeys.Length * 2);
            Array.Resize(ref sortKeys, capacity);
            Array.Resize(ref frameInputs, capacity);
        }

        private void SortVisibleItems()
        {
            EnsureFrameBuffers();
            if (!nativeTapModels.IsCreated) nativeTapModels = new NativeArray<TapModel>(1, Allocator.Persistent);
            NativeArray<FrameInput>.Copy(frameInputs, nativeInputs, items.Count);
            NativeArray<SortKey>.Copy(sortKeys, nativeSortKeys, items.Count);
            connectionFallbacks.Clear();
            var preparation = new PrepareVisibleJob {
                Inputs = nativeInputs, Keys = nativeSortKeys, Geometry = preparedGeometry, TapModels = nativeTapModels, Projection = tapProjection, Fallbacks = connectionFallbacks.AsParallelWriter(),
                Plane0 = frustum[0], Plane1 = frustum[1], Plane2 = frustum[2], Plane3 = frustum[3], Plane4 = frustum[4], Plane5 = frustum[5],
                CameraPosition = cameraPosition, CameraForward = cameraForward, Orthographic = orthographic
            }.Schedule(items.Count, 64);
            preparation.Complete();
            PrepareConnectionFallbacks();
            new SortVisibleJob { Keys = nativeSortKeys.GetSubArray(0, items.Count) }.Schedule().Complete();
            NativeArray<SortKey>.Copy(nativeSortKeys, sortKeys, items.Count);
            visibleItemCount = 0;
            while (visibleItemCount < items.Count && !sortKeys[visibleItemCount].Culled) visibleItemCount++;
            if (visibleItemCount > 0)
                new PackVisibleJob { Inputs = nativeInputs, Keys = nativeSortKeys, Output = packedInstances, TapFrames = packedTapFrames }
                    .Schedule(visibleItemCount, 64).Complete();
        }

        [BurstCompile(CompileSynchronously = true)]
        private struct SortVisibleJob : IJob
        {
            public NativeArray<SortKey> Keys;
            public void Execute() => Keys.Sort(new SortComparer());
        }

        private struct SortComparer : IComparer<SortKey>
        {
            public int Compare(SortKey a, SortKey b)
            {
                if (a.Culled != b.Culled) return a.Culled ? 1 : -1;
                if (a.LayerValue != b.LayerValue) return a.LayerValue < b.LayerValue ? -1 : 1;
                // Keep Arc faces together and preserve Play's face order.
                if (a.ArcGroup != b.ArcGroup) return (int)a.ArcGroup - (int)b.ArcGroup;
                if (a.ArcGroup == ArcSortGroup.Body)
                {
                    int faceOrder = ArcRenderOrder.Compare(a.Order, a.ArcKey, b.Order, b.ArcKey);
                    if (faceOrder != 0) return faceOrder;
                }
                else
                {
                    int depth = b.PrimaryDistance.CompareTo(a.PrimaryDistance);
                    if (depth != 0) return depth;
                    if (a.Order != b.Order) return a.Order < b.Order ? -1 : 1;
                    if (a.Queue != b.Queue) return a.Queue < b.Queue ? -1 : 1;
                    depth = b.Distance.CompareTo(a.Distance);
                    if (depth != 0) return depth;
                }
                return a.Index < b.Index ? -1 : a.Index > b.Index ? 1 : 0;
            }
        }
    }
}
