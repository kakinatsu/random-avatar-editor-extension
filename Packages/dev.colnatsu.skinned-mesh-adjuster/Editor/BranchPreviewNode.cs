using System;
using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using nadena.dev.ndmf.preview;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Editor
{
    // Copy the actual upstream transform paths, including virtual parents. Components
    // are never copied. Bone slot correspondence, not ancestor depth/name, identifies input.
    internal sealed class BranchPreviewNode : IRenderFilterNode
    {
        private readonly Settings settings;
        private readonly Transform reference;
        private readonly int[] indices;
        private readonly Matrix4x4 correction;
        private readonly Bounds sourceBounds;
        private readonly Scene scene;
        private readonly Dictionary<Transform, Transform> shadows = new Dictionary<Transform, Transform>();
        private readonly HashSet<Transform> owned = new HashSet<Transform>();
        private readonly Mesh sourceMesh;
        private readonly SkinnedBoundsEnvelope boundsEnvelope;
        private readonly IObjectRegistry registry;
        private Transform[] upstreamBones, correctedBones;
        private Transform upstreamRoot, inputReference;
        private Transform[] movingRoots;
        private SkinnedMeshRenderer lastProxy;
        private bool disposed;
        public RenderAspects WhatChanged => RenderAspects.Shapes;

        internal BranchPreviewNode(Settings settings, SkinnedMeshRenderer proxy, AdjustmentAnalysis analysis)
        {
            this.settings = settings; reference = analysis.bone; indices = analysis.weightedIndices;
            AdjustmentAnalysis.RequirePreviewTopology(proxy, indices, false);
            sourceMesh = proxy.sharedMesh; correction = AdjustmentMath.Matrix(settings.adjustment, settings.boneLocalPivot);
            sourceBounds = proxy.localBounds;
            boundsEnvelope = new SkinnedBoundsEnvelope(sourceMesh, indices);
            registry = ObjectRegistry.ActiveRegistry;
            scene = EditorSceneManager.NewPreviewScene();
            try { OnFrame(settings.target, proxy); }
            catch { Dispose(); throw; }
        }

        private Transform CreatePath(Transform source)
        {
            if (!source) return null;
            if (shadows.TryGetValue(source, out var found)) return found;
            var parent = CreatePath(source.parent);
            var obj = new GameObject(source.name + " (SMA preview)") { hideFlags = HideFlags.HideAndDontSave };
            SceneManager.MoveGameObjectToScene(obj, scene); obj.transform.SetParent(parent, false);
            shadows.Add(source, obj.transform); owned.Add(obj.transform); return obj.transform;
        }

        private bool OwnSkeleton(Transform[] bones) => indices.Any(i => i < bones.Length && owned.Contains(bones[i]));

        private void PrepareSkeleton(Transform[] bones)
        {
            // Dispose only our roots, never upstream transforms or another filter's proxy.
            foreach (var shadow in shadows.Values.Where(t => t && !t.parent).ToArray()) Object.DestroyImmediate(shadow.gameObject);
            shadows.Clear(); owned.Clear();
            upstreamBones = bones;
            inputReference = bones[indices[0]];
            while (inputReference && indices.Any(i => !bones[i].IsChildOf(inputReference))) inputReference = inputReference.parent;
            if (!inputReference) throw new InvalidOperationException("上流プレビューの影響ボーンに共通の親がありません。");
            // MA records original GameObjects for its replacement bones. Prefer that
            // mapping when available; otherwise the weighted bones' common ancestor works
            // for NDMF's same-topology shadow bones and unregistered virtual root wrappers.
            var originalReference = registry?.GetReference(reference.gameObject, false)?.Object;
            if (originalReference)
                for (var ancestor = bones[indices[0]]; ancestor; ancestor = ancestor.parent)
                    if (registry.GetReference(ancestor.gameObject, false)?.Object == originalReference && indices.All(i => bones[i].IsChildOf(ancestor)))
                    { inputReference = ancestor; break; }
            foreach (var i in indices) CreatePath(bones[i]);
            movingRoots = indices.Any(i => bones[i] == inputReference) ? new[] { inputReference } :
                Enumerable.Range(0, inputReference.childCount).Select(inputReference.GetChild).Where(c => indices.Any(i => bones[i].IsChildOf(c))).ToArray();
            correctedBones = (Transform[])bones.Clone();
            for (var i = 0; i < bones.Length; i++) if (bones[i] && shadows.TryGetValue(bones[i], out var shadow)) correctedBones[i] = shadow;
        }

        public void OnFrame(Renderer original, Renderer proxyRenderer)
        {
            if (disposed) return;
            var proxy = (SkinnedMeshRenderer)proxyRenderer;
            var bones = proxy.bones;
            var ownInput = OwnSkeleton(bones);
            lastProxy = proxy;
            if (!ownInput) upstreamRoot = proxy.rootBone;
            if (!settings || !settings.enabled || !reference || settings.referenceBone != reference)
            { Restore(); AdjusterPreviewState.Clear(settings, this); return; }
            if (proxy.sharedMesh != sourceMesh) { Fail("上流Meshの変更後、プレビューの再構築を待っています。"); return; }
            if (!ownInput && indices.Any(i => i >= bones.Length || !bones[i])) { Fail("上流プレビューの必要なボーン参照がありません。"); return; }
            try
            {
                if (!ownInput && (upstreamBones == null || !upstreamBones.SequenceEqual(bones))) PrepareSkeleton(bones);
                if (!inputReference) { Fail("上流プレビューの基準ボーンが失効しています。"); return; }
                foreach (var entry in shadows)
                {
                    if (!entry.Key || !entry.Value || (entry.Key.parent ? !shadows.TryGetValue(entry.Key.parent, out var parent) || entry.Value.parent != parent : entry.Value.parent))
                    { Fail("上流の骨階層が変更されています。プレビューを再構築してください。"); return; }
                    entry.Value.SetLocalPositionAndRotation(entry.Key.localPosition, entry.Key.localRotation);
                    entry.Value.localScale = entry.Key.localScale;
                }
                var frame = inputReference.localToWorldMatrix;
                var world = frame * correction * frame.inverse;
                foreach (var root in movingRoots)
                {
                    var local = (root.parent ? root.parent.worldToLocalMatrix : Matrix4x4.identity) * world * root.localToWorldMatrix;
                    if (!AdjustmentMath.TryTRS(local, out var position, out var rotation, out var scale))
                    { Fail("上流のScaleとこの補正の組合せを正確に表示できません。補正を戻すかScaleを均等にしてください。"); return; }
                    shadows[root].SetLocalPositionAndRotation(position, rotation); shadows[root].localScale = scale;
                }
                proxy.bones = correctedBones;
                proxy.rootBone = upstreamRoot && shadows.TryGetValue(upstreamRoot, out var rootShadow) ? rootShadow : upstreamRoot;
                var oldFrame = upstreamRoot ? upstreamRoot.localToWorldMatrix : proxy.transform.localToWorldMatrix;
                var seed = AdjustmentMath.TransformBounds(AdjustmentMath.BoundsFrame(proxy).worldToLocalMatrix * world * oldFrame, sourceBounds);
                proxy.localBounds = boundsEnvelope.Calculate(proxy, seed);
                AdjusterPreviewState.Set(settings, this, frame, validate: ValidateCorrection);
            }
            catch (Exception e) { Fail("プレビューを生成できません。" + e.Message); }
        }

        private void Fail(string issue)
        {
            Restore();
            AdjusterPreviewState.Set(settings, this, reference ? reference.localToWorldMatrix : Matrix4x4.identity, issue, ValidateCorrection);
        }
        private string ValidateCorrection(Adjustment value)
        {
            if (!inputReference || movingRoots == null) return "上流プレビューの骨参照を再構築する必要があります。";
            var frame = inputReference.localToWorldMatrix;
            var world = frame * AdjustmentMath.Matrix(value, settings.boneLocalPivot) * frame.inverse;
            foreach (var root in movingRoots)
                if (!root || !AdjustmentMath.TryTRS((root.parent ? root.parent.worldToLocalMatrix : Matrix4x4.identity) * world * root.localToWorldMatrix, out _, out _, out _))
                    return "上流のScaleとこの補正の組合せを正確に表示できません。補正を戻すかScaleを均等にしてください。";
            return null;
        }
        private void Restore(bool onlyIfOwned = false)
        {
            if (!lastProxy || (onlyIfOwned && !OwnSkeleton(lastProxy.bones))) return;
            if (upstreamBones != null && OwnSkeleton(lastProxy.bones)) lastProxy.bones = upstreamBones;
            lastProxy.rootBone = upstreamRoot; lastProxy.localBounds = sourceBounds;
        }
        public void Dispose()
        {
            if (disposed) return;
            Restore(true); disposed = true;
            AdjusterPreviewState.Clear(settings, this);
            if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            shadows.Clear(); owned.Clear();
        }
    }
}
