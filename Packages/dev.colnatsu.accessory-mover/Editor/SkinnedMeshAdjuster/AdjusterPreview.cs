using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using nadena.dev.ndmf.preview;
using UnityEngine;
using Object = UnityEngine.Object;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Editor
{
    internal sealed class AdjusterPreview : IRenderFilter
    {
        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var settings in context.GetComponentsByType<Settings>())
            {
                context.Observe(settings);
                if (!settings.enabled || !settings.target || AdjustmentMath.Identity(settings.adjustment)) continue;
                context.Observe(settings.target.sharedMesh);
                var analysis = AdjustmentAnalysis.EvaluateCached(settings, observer: context);
                if (!analysis.supported || !settings.pivotInitialized) continue;
                foreach (var path in context.ObservePath(analysis.bone)) context.Observe(path);
                foreach (var index in analysis.weightedIndices)
                    foreach (var path in context.ObservePath(settings.target.bones[index])) context.Observe(path);
                groups.Add(RenderGroup.For(settings.target).WithData(settings, (a, b) => a == b));
            }
            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var settings = context.Observe(group.GetData<Settings>());
            var pair = proxyPairs.Single();
            var proxy = (SkinnedMeshRenderer)pair.Item2;
            context.Observe(proxy.sharedMesh);
            var analysis = AdjustmentAnalysis.EvaluateCached(settings, observer: context);
            if (!analysis.supported) throw new InvalidOperationException(analysis.reason);
            return Task.FromResult<IRenderFilterNode>(!analysis.singleBone ?
                new BranchPreviewNode(settings, proxy, analysis) : new SingleBonePreviewNode(settings, proxy, analysis.boneIndex, analysis.weightedIndices));
        }
    }

    internal sealed class SingleBonePreviewNode : IRenderFilterNode
    {
        private readonly Mesh source, output;
        private readonly SkinnedBoundsEnvelope boundsEnvelope;
        private readonly Bounds sourceBounds;
        private readonly Transform expectedBone;
        private readonly int boneIndex;
        private readonly int[] weightedIndices;
        private readonly Matrix4x4 correction;
        private readonly Settings settings;
        private SkinnedMeshRenderer lastProxy;
        public RenderAspects WhatChanged => RenderAspects.Mesh | RenderAspects.Shapes;

        internal SingleBonePreviewNode(Settings settings, SkinnedMeshRenderer proxy, int boneIndex, int[] weightedIndices = null)
        {
            this.settings = settings;
            this.boneIndex = boneIndex;
            this.weightedIndices = weightedIndices ?? new[] { boneIndex };
            AdjustmentAnalysis.RequirePreviewTopology(proxy, this.weightedIndices, true);
            expectedBone = settings.referenceBone;
            source = proxy.sharedMesh; // The upstream result, never a saved old source reference.
            sourceBounds = proxy.localBounds;
            correction = AdjustmentMath.Matrix(settings.adjustment, settings.boneLocalPivot);
            output = Object.Instantiate(source);
            output.name = source.name + " (Skinned Mesh Adjuster preview)";
            output.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                var bindposes = source.bindposes;
                foreach (var index in this.weightedIndices) bindposes[index] = correction * bindposes[index];
                output.bindposes = bindposes;
                boundsEnvelope = new SkinnedBoundsEnvelope(output, this.weightedIndices);
            }
            catch { Object.DestroyImmediate(output); throw; }
            proxy.sharedMesh = output;
            lastProxy = proxy;
        }

        public void OnFrame(Renderer original, Renderer proxyRenderer)
        {
            var proxy = (SkinnedMeshRenderer)proxyRenderer;
            lastProxy = proxy;
            if (proxy.sharedMesh != source && proxy.sharedMesh != output)
            { AdjusterPreviewState.Set(settings, this, expectedBone ? expectedBone.localToWorldMatrix : Matrix4x4.identity, "上流Meshの変更後、プレビューの再構築を待っています。"); return; }
            // NDMF may retain the last graph briefly while rebuilding. Disabled/deleted settings
            // must already be unadjusted; never write to the original renderer even for restoration.
            if (!settings || !settings.enabled || !expectedBone)
            { proxy.sharedMesh = source; proxy.localBounds = sourceBounds; AdjusterPreviewState.Clear(settings, this); return; }
            var bones = proxy.bones;
            // NDMF supplies shadow bones on its proxy. Their identity differs from the
            // source bone even when the pose/space is unchanged; use the upstream proxy
            // bone for rendering and validate the source reference separately.
            if (weightedIndices.Any(i => i >= bones.Length || !bones[i]) || settings.referenceBone != expectedBone)
            { proxy.sharedMesh = source; proxy.localBounds = sourceBounds; AdjusterPreviewState.Set(settings, this, expectedBone.localToWorldMatrix, "上流の必要なボーン参照が変わっています。プレビューを再構築してください。"); return; }
            // NDMF 1.14 copies the upstream renderer (including sharedMesh) on every frame.
            // Reassign our already-generated derivative; never reprocess the source mesh here.
            proxy.sharedMesh = output;
            var bone = bones[boneIndex];
            var frame = AdjustmentMath.BoundsFrame(proxy);
            var inBounds = frame.worldToLocalMatrix * bone.localToWorldMatrix * correction * bone.worldToLocalMatrix * frame.localToWorldMatrix;
            var bounds = AdjustmentMath.TransformBounds(inBounds, sourceBounds);
            proxy.localBounds = boundsEnvelope.Calculate(proxy, bounds);
            AdjusterPreviewState.Set(settings, this, bone.localToWorldMatrix);
        }

        public void Dispose()
        {
            AdjusterPreviewState.Clear(settings, this);
            if (lastProxy && lastProxy.sharedMesh == output)
            { lastProxy.sharedMesh = source; lastProxy.localBounds = sourceBounds; }
            if (output) Object.DestroyImmediate(output);
        }
    }
}
