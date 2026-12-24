using System;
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
            InPhase(BuildPhase.Transforming).AfterPlugin("nadena.dev.modular-avatar")
                .Run("Apply accessory adjustments", context => Apply(context.AvatarRootObject, context))
                .PreviewingWith(new AdjusterPreview());
        }

        internal static void Apply(GameObject avatar, BuildContext context = null)
        {
            var settings = avatar.GetComponentsInChildren<Settings>(true);
            var active = settings.Where(s => s.enabled && !AdjustmentMath.Identity(s.adjustment)).ToArray();
            // Preflight the entire build before moving even one bone.
            var analyses = active.Select(s => AdjustmentAnalysis.Evaluate(s, avatar)).ToArray();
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
                        var correction = AdjustmentMath.Matrix(active[i].adjustment, active[i].boneLocalPivot);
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
                var correction = AdjustmentMath.Matrix(active[i].adjustment, active[i].boneLocalPivot);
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
}
