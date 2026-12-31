using System;
using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using UnityEngine;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;
using Object = UnityEngine.Object;

[assembly: ExportsPlugin(typeof(Kakinatsu.SkinnedMeshAdjuster.Editor.AdjusterPlugin))]
namespace Kakinatsu.SkinnedMeshAdjuster.Editor
{
    public sealed class AdjusterPlugin : Plugin<AdjusterPlugin>
    {
        public override string QualifiedName => "com.kakinatsu.skinned-mesh-adjuster";
        public override string DisplayName => "衣装の小物だけ動かすくん";
        protected override void Configure()
        {
            InPhase(BuildPhase.Transforming).BeforePlugin("nadena.dev.modular-avatar")
                .Run("Record accessory reference bones", context => context.GetState<BuildReferences>().Record(context.AvatarRootObject));
            InPhase(BuildPhase.Transforming).AfterPlugin("nadena.dev.modular-avatar")
                .Run("Apply accessory adjustments", context => Apply(context.AvatarRootObject, context))
                .PreviewingWith(new AdjusterPreview());
        }

        internal static void Apply(GameObject avatar, BuildContext context = null)
        {
            var settings = avatar.GetComponentsInChildren<Settings>(true);
            var active = settings.Where(s => s.enabled && !AdjustmentMath.Identity(s.adjustment)).ToArray();
            // Preflight the entire build before moving even one bone.
            var references = context?.GetState<BuildReferences>();
            var analyses = active.Select(s => AdjustmentAnalysis.Evaluate(s, avatar, references: references)).ToArray();
            for (var i = 0; i < active.Length; i++)
                if (!analyses[i].supported || !active[i].pivotInitialized)
                    throw new InvalidOperationException(active[i].name + ": " + analyses[i].reason + "（Skinned Mesh Adjuster）");
            var generated = new Mesh[active.Length];
            var bounds = new SkinnedBoundsEnvelope[active.Length];
            try
            {
                for (var i = 0; i < active.Length; i++)
                {
                    var source = active[i].target.sharedMesh;
                    if (analyses[i].application == AdjustmentApplication.IndependentMesh)
                    {
                        generated[i] = Object.Instantiate(source);
                        generated[i].name = source.name + " (Skinned Mesh Adjuster)";
                        generated[i].hideFlags = HideFlags.None;
                        var poses = source.bindposes;
                        var correction = analyses[i].correction;
                        foreach (var index in analyses[i].weightedIndices) poses[index] = correction * poses[index];
                        generated[i].bindposes = poses;
                    }
                    bounds[i] = new SkinnedBoundsEnvelope(generated[i] ? generated[i] : source, analyses[i].weightedIndices);
                }
            }
            catch
            {
                foreach (var mesh in generated) if (mesh) Object.DestroyImmediate(mesh);
                throw;
            }
            for (var i = 0; i < active.Length; i++)
            {
                var bone = analyses[i].bone;
                var oldWorld = bone.localToWorldMatrix;
                var renderer = active[i].target;
                var correction = analyses[i].correction;
                var worldCorrection = oldWorld * correction * oldWorld.inverse;
                var oldBoundsFrame = AdjustmentMath.BoundsFrame(renderer).localToWorldMatrix;
                var oldBounds = renderer.localBounds;
                if (analyses[i].application == AdjustmentApplication.ExistingBone)
                {
                    foreach (var root in analyses[i].movingRoots)
                    {
                        var local = analyses[i].CorrectedLocal(root, correction);
                        if (!AdjustmentMath.TryTRS(local, out var position, out var rotation, out var scale)) throw new InvalidOperationException("非TRS補正");
                        root.SetLocalPositionAndRotation(position, rotation);
                        root.localScale = scale;
                    }
                }
                else
                {
                    renderer.sharedMesh = generated[i];
                    context?.AssetSaver.SaveAsset(generated[i]);
                }
                renderer.localBounds = AdjustmentMath.TransformBounds(AdjustmentMath.BoundsFrame(renderer).worldToLocalMatrix * worldCorrection * oldBoundsFrame, oldBounds);
                renderer.localBounds = bounds[i].Calculate(renderer, renderer.localBounds);
            }
            foreach (var component in settings) Object.DestroyImmediate(component);
        }
    }

    // Modular Avatar runs before us and may replace the bone that a correction is based on. Merge Armature rebinds the
    // renderer to the avatar's bone and deletes the outfit's; Scale Adjuster rebinds it to a scaled child of the bone.
    // Remember enough beforehand to find the space of the original bone afterwards.
    internal sealed class BuildReferences
    {
        private sealed class Reference
        {
            internal int slot; // Bone slot of the reference bone, or -1 if only its descendants have weights.
            internal Matrix4x4 bindpose;
            internal Transform avatar;
            internal Matrix4x4 inAvatar;
        }
        private readonly Dictionary<Settings, Reference> references = new Dictionary<Settings, Reference>();

        internal void Record(GameObject avatar)
        {
            foreach (var settings in avatar.GetComponentsInChildren<Settings>(true))
            {
                if (!settings.pivotInitialized || !settings.referenceBone || !settings.target || !settings.target.sharedMesh) continue;
                var mesh = settings.target.sharedMesh; var bones = settings.target.bones;
                int[] indices;
                try { indices = AdjustmentAnalysis.ReadIndices(mesh, true); }
                catch (Exception) { continue; } // Apply reports unreadable weights.
                // A reference that is already different was changed by the user, and must still stop the build.
                if (AdjustmentAnalysis.CommonBone(bones, indices) != settings.referenceBone) continue;
                var slot = Array.FindIndex(indices, i => bones[i] == settings.referenceBone);
                if (slot >= 0) slot = indices[slot];
                var poses = mesh.bindposes;
                if (slot >= poses.Length) continue;
                references[settings] = new Reference { slot = slot, bindpose = slot >= 0 ? poses[slot] : Matrix4x4.identity,
                    avatar = avatar.transform, inAvatar = avatar.transform.worldToLocalMatrix * settings.referenceBone.localToWorldMatrix };
            }
        }

        internal bool TryGetFrame(Settings settings, out Matrix4x4 frame)
        {
            frame = Matrix4x4.identity;
            if (!references.TryGetValue(settings, out var reference)) return false;
            if (reference.slot < 0) { frame = reference.avatar.localToWorldMatrix * reference.inAvatar; return true; }
            // Whoever replaces a weighted bone changes its bindpose to match, so the difference is the original space.
            var bones = settings.target.bones; var poses = settings.target.sharedMesh.bindposes;
            if (reference.slot >= bones.Length || reference.slot >= poses.Length || !bones[reference.slot]) return false;
            frame = bones[reference.slot].localToWorldMatrix * poses[reference.slot] * reference.bindpose.inverse;
            return true;
        }
    }
}
