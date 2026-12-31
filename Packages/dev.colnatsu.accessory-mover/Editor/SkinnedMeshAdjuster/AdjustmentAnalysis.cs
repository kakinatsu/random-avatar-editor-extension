using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using nadena.dev.ndmf.preview;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using VRC.SDK3.Avatars.Components;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Editor
{
    internal enum AdjustmentApplication { ExistingBone, IndependentMesh }

    internal sealed class AdjustmentAnalysis
    {
        internal bool supported;
        internal string reason;
        internal Transform bone;
        internal int boneIndex;
        internal int[] weightedIndices;
        internal bool singleBone;
        internal Transform[] movingRoots;
        internal AdjustmentApplication application;
        internal string independentReason;
        internal Matrix4x4 correction; // In the space of bone.

        private sealed class RendererUse
        {
            internal Renderer renderer;
            internal Transform[] weightedBones;
        }
        private sealed class AnimatedPaths
        {
            internal Transform owner;
            internal HashSet<string> paths;
            internal string kind;
        }
        private sealed class Inputs
        {
            internal string error;
            internal SkinnedMeshRenderer target;
            internal Mesh mesh;
            internal int meshRevision;
            internal Transform[] bones;
            internal int[] indices;
            internal Matrix4x4[] poses;
            internal Transform bone;
            internal RendererUse[] renderers;
            internal Transform[] humans;
            internal AnimatedPaths[] animations;
            internal Dictionary<Transform, IConstraint[]> constraints;
            internal IConstraint[] externalConstraints;
        }
        private sealed class CachedInputs
        {
            internal ComputeContext context;
            internal Inputs inputs;
            internal SkinnedMeshRenderer target;
            internal Mesh mesh;
            internal Transform[] bones;
            internal int meshRevision;
        }
        private static readonly ConditionalWeakTable<Settings, CachedInputs> Cache = new ConditionalWeakTable<Settings, CachedInputs>();
        private static AdjustmentAnalysis No(string why) => new AdjustmentAnalysis { reason = why };

        internal static bool SceneObject(GameObject obj)
        {
            if (!obj || !obj.scene.IsValid() || EditorUtility.IsPersistent(obj)) return false;
            for (var t = obj.transform; t; t = t.parent) if (t.gameObject.hideFlags != HideFlags.None) return false;
            return true;
        }

        // Builds always use fresh inputs. Editor callers explicitly opt into dependency tracking.
        internal static AdjustmentAnalysis Evaluate(Settings settings, GameObject scope = null, bool validateAdjustment = true, Adjustment? candidate = null, BuildReferences references = null)
        {
            Invalidate(settings);
            return EvaluateInputs(settings, ReadInputs(settings, scope, null), scope, validateAdjustment, candidate, references);
        }

        internal static AdjustmentAnalysis EvaluateCached(Settings settings, bool validateAdjustment = true, Adjustment? candidate = null, ComputeContext observer = null)
        {
            if (!settings) return No("対象設定がありません。");
            var entry = Cache.GetValue(settings, _ => new CachedInputs());
            var target = settings.target;
            var mesh = target ? target.sharedMesh : null;
            var currentBones = target ? target.bones : Array.Empty<Transform>();
            if (entry.context == null || entry.context.IsInvalidated || entry.target != target || entry.mesh != mesh ||
                (mesh && entry.meshRevision != EditorUtility.GetDirtyCount(mesh)) ||
                !(entry.bones ?? Array.Empty<Transform>()).SequenceEqual(currentBones) ||
                (entry.inputs?.indices != null && CommonBone(currentBones, entry.inputs.indices) != entry.inputs.bone))
            {
                entry.context?.Invalidate();
                entry.context = new ComputeContext("Skinned Mesh Adjuster structure: " + settings.name);
                entry.target = target; entry.mesh = mesh; entry.bones = currentBones;
                entry.meshRevision = mesh ? EditorUtility.GetDirtyCount(mesh) : 0;
                entry.inputs = ReadInputs(settings, null, entry.context);
            }
            if (observer != null) entry.context.Invalidates(observer);
            return EvaluateInputs(settings, entry.inputs, null, validateAdjustment, candidate);
        }

        internal static void Invalidate(Settings settings)
        {
            if (!ReferenceEquals(settings, null) && Cache.TryGetValue(settings, out var entry))
            { entry.context?.Invalidate(); Cache.Remove(settings); }
        }

        private static Inputs ReadInputs(Settings settings, GameObject scope, ComputeContext context)
        {
            var input = new Inputs();
            if (!settings) { input.error = "対象設定がありません。"; return input; }
            context?.Observe(settings, s => s.target);
            input.target = settings.target;
            if (!input.target || input.target.gameObject != settings.gameObject || settings.GetComponents<SkinnedMeshRenderer>().Length != 1)
            { input.error = "自身にSMRが1つあるGameObjectを対象にしてください。"; return input; }
            var renderer = input.target;
            context?.GetComponents<Cloth>(renderer.gameObject);
            if (renderer.GetComponent<Cloth>()) { input.error = "Clothによる変形との連携は未対応です。"; return input; }
            WatchRenderer(context, renderer);
            input.mesh = renderer.sharedMesh;
            input.bones = renderer.bones;
            if (!input.mesh) { input.error = "メッシュが設定されていません。"; return input; }
            input.meshRevision = EditorUtility.GetDirtyCount(input.mesh);
            context?.Observe(input.mesh);
            try { input.indices = ReadIndices(input.mesh, true); }
            catch (Exception e) { input.error = "ウェイトを取得できません。Import Settingsは変更しません。" + e.Message; return input; }
            var poses = input.mesh.bindposes;
            input.poses = poses;
            if (input.indices.Length == 0 || input.indices.Any(i => i < 0 || i >= input.bones.Length || !input.bones[i] || i >= poses.Length))
            { input.error = "必要なボーン参照またはbindposeがありません。"; return input; }
            if (input.indices.Any(i => !AdjustmentMath.Finite(poses[i]))) { input.error = "bindposeの座標が不正です。"; return input; }
            input.bone = CommonBone(input.bones, input.indices);
            if (!input.bone) { input.error = "小物のボーンに共通の親がありません。"; return input; }
            if (context != null)
                foreach (var i in input.indices) context.ObservePath(input.bones[i]).ToArray();

            // Only Renderer usage can make our bone edit move a different visible object.
            // Unrelated Colliders, scripts and MA marker tags do not enter this query.
            var renderers = context != null ? context.GetComponentsByType<Renderer>().ToArray() :
                (scope ? new[] { scope } : settings.gameObject.scene.GetRootGameObjects().Where(SceneObject))
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
            input.renderers = renderers.Where(r => r && r != renderer && r.gameObject.scene == settings.gameObject.scene && (scope || SceneObject(r.gameObject)))
                .Select(r => {
                    WatchRenderer(context, r);
                    var used = Array.Empty<Transform>();
                    if (r is SkinnedMeshRenderer smr && smr.sharedMesh)
                    {
                        context?.Observe(smr.sharedMesh);
                        var otherBones = smr.bones;
                        try { used = ReadIndices(smr.sharedMesh, false).Where(i => i >= 0 && i < otherBones.Length && otherBones[i]).Select(i => otherBones[i]).Distinct().ToArray(); }
                        catch { used = otherBones.Where(b => b).ToArray(); }
                    }
                    return new RendererUse { renderer = r, weightedBones = used };
                }).ToArray();

            var humans = new List<Transform>();
            var animations = new List<AnimatedPaths>();
            for (var ancestor = input.bone; ancestor; ancestor = ancestor.parent)
            {
                var obj = ancestor.gameObject;
                var animators = context != null ? context.GetComponents<Animator>(obj) : obj.GetComponents<Animator>();
                foreach (var animator in animators)
                {
                    context?.Observe(animator);
                    if (animator.isHuman)
                        for (var h = 0; h < (int)HumanBodyBones.LastBone; h++)
                        { var human = animator.GetBoneTransform((HumanBodyBones)h); if (human) humans.Add(human); }
                    if (animator.runtimeAnimatorController) AddAnimation(animations, ancestor, animator.runtimeAnimatorController.animationClips, "Animator", context);
                }
                var descriptors = context != null ? context.GetComponents<VRCAvatarDescriptor>(obj) : obj.GetComponents<VRCAvatarDescriptor>();
                foreach (var descriptor in descriptors)
                {
                    context?.Observe(descriptor);
                    if (!descriptor.customizeAnimationLayers) continue;
                    var layers = (descriptor.baseAnimationLayers ?? Array.Empty<VRCAvatarDescriptor.CustomAnimLayer>()).Concat(descriptor.specialAnimationLayers ?? Array.Empty<VRCAvatarDescriptor.CustomAnimLayer>());
                    foreach (var layer in layers.Where(l => !l.isDefault && l.animatorController))
                        AddAnimation(animations, ancestor, layer.animatorController.animationClips, "Playable Layer", context);
                }
                var legacy = context != null ? context.GetComponents<Animation>(obj) : obj.GetComponents<Animation>();
                foreach (var animation in legacy)
                { context?.Observe(animation); AddAnimation(animations, ancestor, animation.Cast<AnimationState>().Select(s => s.clip), "Animation", context); }
            }
            input.humans = humans.ToArray(); input.animations = animations.ToArray();
            input.externalConstraints = (context != null ? context.GetComponentsByType<IConstraint>() :
                (scope ? new[] { scope } : settings.gameObject.scene.GetRootGameObjects().Where(SceneObject))
                .SelectMany(root => root.GetComponentsInChildren<IConstraint>(true)))
                .Where(c => (Component)c && ((Component)c).gameObject.scene == settings.gameObject.scene && (scope || SceneObject(((Component)c).gameObject))).ToArray();
            foreach (var constraint in input.externalConstraints) context?.Observe((Component)constraint);
            input.constraints = new Dictionary<Transform, IConstraint[]>();
            foreach (var root in new[] { input.bone }.Concat(Enumerable.Range(0, input.bone.childCount).Select(input.bone.GetChild)))
            {
                var components = context != null ? context.GetComponents<Component>(root.gameObject) : root.GetComponents<Component>();
                var constraints = components.OfType<IConstraint>().ToArray();
                foreach (var constraint in constraints) context?.Observe((Component)constraint);
                input.constraints[root] = constraints;
            }
            return input;
        }

        private static void WatchRenderer(ComputeContext context, Renderer renderer)
        {
            if (context == null) return;
            context.ObservePath(renderer.transform).ToArray();
            context.Observe(renderer, r => r.probeAnchor);
            context.Observe(renderer, r => r.lightProbeProxyVolumeOverride);
            if (renderer is SkinnedMeshRenderer smr)
            {
                context.Observe(smr, r => r.sharedMesh);
                context.Observe(smr, r => r.rootBone);
                context.Observe(smr, r => r.bones, Enumerable.SequenceEqual);
            }
        }

        internal static Transform CommonBone(Transform[] bones, int[] indices)
        {
            if (indices.Length == 0 || indices.Any(i => i < 0 || i >= bones.Length || !bones[i])) return null;
            var common = bones[indices[0]];
            while (common && indices.Any(i => !bones[i].IsChildOf(common))) common = common.parent;
            return common;
        }

        private static void AddAnimation(List<AnimatedPaths> result, Transform owner, IEnumerable<AnimationClip> clips, string kind, ComputeContext context)
        {
            var paths = new HashSet<string>();
            foreach (var clip in clips.Where(c => c).Distinct())
            {
                context?.Observe(clip);
                foreach (var binding in AnimationUtility.GetCurveBindings(clip)) if (binding.type == typeof(Transform)) paths.Add(binding.path);
            }
            result.Add(new AnimatedPaths { owner = owner, paths = paths, kind = kind });
        }

        internal static int[] ReadIndices(Mesh mesh, bool validate)
        {
            var used = new HashSet<int>();
            using (var counts = mesh.GetBonesPerVertex())
            using (var weights = mesh.GetAllBoneWeights())
            {
                if (validate && (counts.Length != mesh.vertexCount || counts.Length == 0)) throw new InvalidOperationException("頂点ウェイトを読み取れません。");
                var cursor = 0;
                foreach (var count in counts)
                {
                    var sum = 0f;
                    for (var j = 0; j < count; j++)
                    {
                        if (cursor >= weights.Length) throw new InvalidOperationException("ボーンウェイトが不正です。");
                        var w = weights[cursor++];
                        if (validate && (!AdjustmentMath.Finite(w.weight) || w.weight < 0)) throw new InvalidOperationException("ボーンウェイトが不正です。");
                        sum += w.weight; if (w.weight > 0) used.Add(w.boneIndex);
                    }
                    if (validate && Mathf.Abs(sum - 1) > .0001f) throw new InvalidOperationException("正規化されていないウェイトは未対応です。");
                }
                if (cursor != weights.Length) throw new InvalidOperationException("ボーンウェイトの個数が一致しません。");
            }
            return used.OrderBy(i => i).ToArray();
        }

        private static AdjustmentAnalysis EvaluateInputs(Settings settings, Inputs input, GameObject scope, bool validate, Adjustment? candidate, BuildReferences references = null)
        {
            if (input.error != null) return No(input.error);
            var renderer = input.target; var indices = input.indices; var bones = input.bones; var bone = input.bone;
            var value = candidate ?? settings.adjustment;
            if (validate && (!AdjustmentMath.Valid(value) || (settings.uniformScale && !AdjustmentMath.Uniform(value.scale)))) return No("補正値が不正です。Scaleは有限の正数にしてください。");
            if (!bone || indices.Any(i => !bones[i] || bones[i].gameObject.scene != settings.gameObject.scene)) return No("必要なボーンがない、またはRendererと別のシーンにあります。");
            if (scope && (indices.Any(i => !bones[i].IsChildOf(scope.transform)) || (renderer.rootBone && !renderer.rootBone.IsChildOf(scope.transform)))) return No("ビルド用アバター外のボーン参照があります。");
            if (indices.Any(i => !Invertible(bones[i].localToWorldMatrix)) || !Invertible(AdjustmentMath.BoundsFrame(renderer).localToWorldMatrix) || !Invertible(bone.localToWorldMatrix)) return No("ボーンの座標が不正です。元TransformのScaleを確認してください。");
            var frame = Matrix4x4.identity;
            var replaced = settings.pivotInitialized && settings.referenceBone != bone;
            if (replaced && (references == null || !references.TryGetFrame(settings, out frame))) return No("参照ボーンが変更されています。設定を付け直して基準を初期化してください。");
            if (settings.pivotInitialized && !AdjustmentMath.Finite(settings.boneLocalPivot)) return No("保存された中心座標が不正です。");
            var single = indices.All(i => bones[i] == bone);
            var result = new AdjustmentAnalysis { supported = true, bone = bone, boneIndex = indices[0], weightedIndices = indices, singleBone = single,
                application = AdjustmentApplication.ExistingBone, reason = "既存ボーン操作（自動）", movingRoots = new[] { bone } };
            var correction = AdjustmentMath.Matrix(value, settings.boneLocalPivot);
            // The saved pivot and values are in the reference bone's space, not that of the bone which replaced it.
            if (replaced) { var toBone = bone.worldToLocalMatrix * frame; correction = toBone * correction * toBone.inverse; }
            result.correction = correction;
            if (!AdjustmentMath.Finite(correction) || !AdjustmentMath.Finite(bone.localToWorldMatrix * correction * bone.worldToLocalMatrix) ||
                indices.Any(i => !AdjustmentMath.Finite(correction * input.poses[i]))) return No("補正行列を有限の座標で表現できません。値を小さくしてください。");
            string Check(Transform root)
            {
                if (renderer.transform.IsChildOf(root)) return "小物が、小物を動かすボーンの中にあります。";
                if (input.humans.Any(h => h && h.IsChildOf(root))) return "Humanoid基本ボーンを維持します。";
                if (input.renderers.Any(other => OtherRendererAffected(other, root))) return "同じボーンを、別Rendererも使っています。";
                foreach (var constraint in input.externalConstraints)
                {
                    if (!(Component)constraint || !constraint.constraintActive || constraint.weight <= 0 || ((Component)constraint).transform.IsChildOf(root)) continue;
                    for (var source = 0; source < constraint.sourceCount; source++)
                    {
                        var influence = constraint.GetSource(source);
                        if (influence.weight > 0 && influence.sourceTransform && influence.sourceTransform.IsChildOf(root))
                            return "小物のボーンを参照するConstraintが、別のオブジェクトを動かしています。";
                    }
                }
                foreach (var animation in input.animations)
                    if (animation.paths.Contains(AnimationUtility.CalculateTransformPath(root, animation.owner))) return "小物の基準ボーン「" + root.name + "」が" + animation.kind + "で上書きされます。";
                if (input.constraints.TryGetValue(root, out var constraints) && constraints.Any(c => (Component)c && c.constraintActive && c.weight > 0)) return "小物の基準ボーンがConstraintで上書きされます。";
                if (validate && !AdjustmentMath.TryTRS(result.CorrectedLocal(root, correction), out _, out _, out _)) return "既存ボーンのTRSではこの補正を正確に表現できません。";
                return null;
            }
            var problem = Check(bone);
            if (problem != null && !single && indices.All(i => bones[i] != bone))
            {
                var children = Enumerable.Range(0, bone.childCount).Select(bone.GetChild).Where(c => indices.Any(i => bones[i].IsChildOf(c))).ToArray();
                if (children.Length > 0 && children.All(c => Check(c) == null)) { result.movingRoots = children; problem = null; }
            }
            if (problem == null) return result;
            if (!single) return No(problem + " 複数のボーンで動く小物なので、この状態では動かせません。");
            result.application = AdjustmentApplication.IndependentMesh; result.reason = "独立補正（自動）"; result.independentReason = problem;
            return result;
        }

        private static bool OtherRendererAffected(RendererUse other, Transform root)
        {
            var renderer = other.renderer;
            if (!renderer) return false;
            return renderer.transform.IsChildOf(root) || (renderer.probeAnchor && renderer.probeAnchor.IsChildOf(root)) ||
                (renderer.lightProbeProxyVolumeOverride && renderer.lightProbeProxyVolumeOverride.transform.IsChildOf(root)) ||
                (renderer is SkinnedMeshRenderer smr && smr.rootBone && smr.rootBone.IsChildOf(root)) || other.weightedBones.Any(b => b && b.IsChildOf(root));
        }

        internal Matrix4x4 CorrectedLocal(Transform root, Matrix4x4 correction)
        {
            var local = Matrix4x4.TRS(root.localPosition, root.localRotation, root.localScale);
            return root == bone ? local * correction : correction * local;
        }

        internal static void RequirePreviewTopology(SkinnedMeshRenderer proxy, int[] indices, bool singleBone)
        {
            if (!proxy.sharedMesh) throw new InvalidOperationException("上流プレビューのMeshが失効しています。");
            var used = ReadIndices(proxy.sharedMesh, true);
            var bones = proxy.bones; var poses = proxy.sharedMesh.bindposes;
            if (!used.SequenceEqual(indices) || indices.Any(i => i < 0 || i >= bones.Length || !bones[i] || i >= poses.Length) ||
                (singleBone && indices.Any(i => bones[i] != bones[indices[0]])))
                throw new InvalidOperationException("上流プラグインが変更したボーン構成のプレビュー連携は未対応です。元データは変更していません。");
        }
        private static bool Invertible(Matrix4x4 m) => AdjustmentMath.Finite(m) && AdjustmentMath.Finite(m.determinant) && Mathf.Abs(m.determinant) > .000000000001f && AdjustmentMath.Finite(m.inverse);
    }
}
