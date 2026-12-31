using System;
using System.Collections.Generic;
using System.Linq;
using Kakinatsu.SkinnedMeshAdjuster.Editor;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Tests
{
    public sealed class HumanoidTests
    {
        private GameObject avatar;
        private Avatar human;
        private readonly Dictionary<HumanBodyBones, Transform> skeleton = new Dictionary<HumanBodyBones, Transform>();
        private Mesh mesh;
        private Settings settings;
        private SkinnedMeshRenderer hat;

        private Transform Bone(HumanBodyBones bone, Transform parent, Vector3 position)
        {
            var t = new GameObject(bone.ToString()).transform; t.SetParent(parent, false); t.localPosition = position;
            skeleton.Add(bone, t); return t;
        }
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); skeleton.Clear();
            avatar = new GameObject("SMA humanoid fixture");
            var hips = Bone(HumanBodyBones.Hips, avatar.transform, Vector3.up);
            var spine = Bone(HumanBodyBones.Spine, hips, Vector3.up * 0.2f);
            var chest = Bone(HumanBodyBones.Chest, spine, Vector3.up * 0.2f);
            var neck = Bone(HumanBodyBones.Neck, chest, Vector3.up * 0.15f);
            Bone(HumanBodyBones.Head, neck, Vector3.up * 0.15f);
            for (var side = 0; side < 2; side++)
            {
                var sign = side == 0 ? -1 : 1;
                var shoulder = Bone(side == 0 ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder, chest, new Vector3(sign * 0.12f, 0.1f, 0));
                var arm = Bone(side == 0 ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm, shoulder, Vector3.right * sign * 0.08f);
                var elbow = Bone(side == 0 ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm, arm, Vector3.right * sign * 0.3f);
                Bone(side == 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand, elbow, Vector3.right * sign * 0.25f);
                var leg = Bone(side == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg, hips, new Vector3(sign * 0.09f, -0.05f, 0));
                var knee = Bone(side == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg, leg, new Vector3(0, -0.45f, 0.02f));
                Bone(side == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot, knee, new Vector3(0, -0.45f, -0.02f));
            }
            var description = new HumanDescription {
                human = skeleton.Select(pair => new HumanBone { boneName=pair.Value.name, humanName=HumanTrait.BoneName[(int)pair.Key], limit=new HumanLimit { useDefaultValues=true } }).ToArray(),
                skeleton = avatar.GetComponentsInChildren<Transform>().Select(t => new SkeletonBone { name=t.name, position=t.localPosition, rotation=t.localRotation, scale=t.localScale }).ToArray(),
                upperArmTwist=0.5f, lowerArmTwist=0.5f, upperLegTwist=0.5f, lowerLegTwist=0.5f, armStretch=0.05f, legStretch=0.05f
            };
            human = AvatarBuilder.BuildHumanAvatar(avatar, description);
            Assert.IsTrue(human.isValid); Assert.IsTrue(human.isHuman);
            var animator = avatar.AddComponent<Animator>(); animator.avatar = human; Assert.IsTrue(animator.isHuman);
            hat = new GameObject("Hat").AddComponent<SkinnedMeshRenderer>(); hat.transform.SetParent(avatar.transform, false);
            mesh = new Mesh { name="Humanoid shared Head source" };
            mesh.vertices = new[] { new Vector3(-0.25f, 1.8f, 0), new Vector3(0.25f, 1.8f, 0), new Vector3(0, 2, 0.04f) };
            mesh.triangles = new[] { 0, 2, 1 }; mesh.normals = Enumerable.Repeat(Vector3.back, 3).ToArray();
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0=0, weight0=1 }, 3).ToArray();
            mesh.bindposes = new[] { skeleton[HumanBodyBones.Head].worldToLocalMatrix }; mesh.RecalculateBounds();
            hat.sharedMesh = mesh; hat.bones = new[] { skeleton[HumanBodyBones.Head] }; hat.rootBone = skeleton[HumanBodyBones.Head];
            hat.localBounds = AdjustmentMath.TransformBounds(hat.rootBone.worldToLocalMatrix, mesh.bounds);
            settings = hat.gameObject.AddComponent<Settings>(); settings.target = hat;
            Selection.activeGameObject = hat.gameObject; Undo.ClearAll();
        }
        [TearDown]
        public void TearDown()
        {
            AdjusterSession.Exit(); Selection.objects = Array.Empty<Object>(); Undo.ClearAll();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // A full NDMF build saves the unsaved assets its copy still refers to.
            if (mesh && !EditorUtility.IsPersistent(mesh)) Object.DestroyImmediate(mesh);
            if (human && !EditorUtility.IsPersistent(human)) Object.DestroyImmediate(human);
        }
        private static Vector3[] Bake(SkinnedMeshRenderer renderer)
        {
            var output = new Mesh();
            try { renderer.BakeMesh(output, true); return output.vertices.Select(renderer.transform.TransformPoint).ToArray(); }
            finally { Object.DestroyImmediate(output); }
        }
        private static float Error(Vector3[] a, Vector3[] b) => a.Zip(b, Vector3.Distance).Max();
        private static void Pose(HumanPoseHandler handler, float value)
        {
            var pose = new HumanPose(); handler.GetHumanPose(ref pose);
            pose.muscles[Array.IndexOf(HumanTrait.MuscleName, "Head Turn Left-Right")] = value;
            handler.SetHumanPose(ref pose);
        }
        [Test]
        public void RealHumanoidHeadUsesIndependentMeshAcrossMusclePoses()
        {
            var head = skeleton[HumanBodyBones.Head];
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position=new Vector3(0.13f, 0.04f, 0.02f), rotation=new Vector3(10, 25, 8), scale=Vector3.one * 1.2f }, out var reason), reason);
            Assert.AreEqual(AdjustmentApplication.IndependentMesh, AdjustmentAnalysis.Evaluate(settings).application);
            var clone = Object.Instantiate(avatar); var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
            Mesh generated = null;
            try
            {
                AdjusterPlugin.Apply(clone); var built = clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>(); generated = built.sharedMesh;
                using (var sourcePose = new HumanPoseHandler(human, avatar.transform))
                using (var buildPose = new HumanPoseHandler(human, clone.transform))
                using (var node = new SingleBonePreviewNode(settings, proxy, 0))
                    foreach (var value in new[] { 0f, 0.6f, -0.5f })
                    {
                        Pose(sourcePose, value); Pose(buildPose, value);
                        var correction = head.localToWorldMatrix * AdjustmentMath.Matrix(settings.adjustment, settings.boneLocalPivot) * head.worldToLocalMatrix;
                        var expected = Bake(hat).Select(correction.MultiplyPoint3x4).ToArray();
                        proxy.sharedMesh = mesh; node.OnFrame(hat, proxy);
                        var error = Error(Bake(proxy), expected); TestContext.WriteLine($"Humanoid head muscle={value}, maxWorldErrorMetres={error:R}");
                        Assert.Less(error, 0.0001f); Assert.Less(Error(Bake(built), expected), 0.0001f);
                        Assert.IsTrue(AdjustmentMath.Near(head.localToWorldMatrix, built.bones[0].localToWorldMatrix));
                    }
            }
            finally { Object.DestroyImmediate(proxy.gameObject); Object.DestroyImmediate(clone); if (generated && generated != mesh) Object.DestroyImmediate(generated); }
        }

        [Test]
        public void MultiHumanoidJointClothingIsRejectedWithoutSavingAdjustment()
        {
            hat.bones = new[] { skeleton[HumanBodyBones.Head], skeleton[HumanBodyBones.Spine] };
            mesh.bindposes = hat.bones.Select(b => b.worldToLocalMatrix).ToArray();
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0=0, weight0=0.5f, boneIndex1=1, weight1=0.5f }, 3).ToArray();
            var before = hat.bones.Select(b => b.localToWorldMatrix).ToArray();
            Assert.IsFalse(AdjusterOperations.Set(settings, new Adjustment { position=Vector3.right, scale=Vector3.one }, out var reason));
            StringAssert.Contains("Humanoid", reason); Assert.AreEqual(Adjustment.Identity.position, settings.adjustment.position);
            CollectionAssert.AreEqual(before, hat.bones.Select(b => b.localToWorldMatrix));
        }

        [Test]
        public void DedicatedBranchesBelowRealHumanoidHeadKeepBasicBonesUnchanged()
        {
            var head = skeleton[HumanBodyBones.Head];
            var left = new GameObject("Hat_Left").transform; left.SetParent(head, false); left.localPosition = Vector3.left * 0.12f;
            var right = new GameObject("Hat_Right").transform; right.SetParent(head, false); right.localPosition = Vector3.right * 0.12f;
            hat.bones = new[] { left, right }; mesh.bindposes = hat.bones.Select(t => t.worldToLocalMatrix).ToArray();
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0=0, weight0=0.5f, boneIndex1=1, weight1=0.5f }, 3).ToArray();
            using (var handler = new HumanPoseHandler(human, avatar.transform)) Pose(handler, 0.6f);
            var basicBefore = skeleton.ToDictionary(pair => pair.Key, pair => pair.Value.localToWorldMatrix);
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position=Vector3.right * 0.1f, rotation=new Vector3(0, 20, 15), scale=Vector3.one * 1.25f }, out var reason), reason);
            var analysis = AdjustmentAnalysis.Evaluate(settings); Assert.IsTrue(analysis.supported, analysis.reason);
            CollectionAssert.AreEquivalent(new[] { left, right }, analysis.movingRoots);
            var world = head.localToWorldMatrix * AdjustmentMath.Matrix(settings.adjustment, settings.boneLocalPivot) * head.worldToLocalMatrix;
            var expected = Bake(hat).Select(world.MultiplyPoint3x4).ToArray();
            var clone = Object.Instantiate(avatar); var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                using (var node = new BranchPreviewNode(settings, proxy, analysis))
                {
                    node.OnFrame(hat, proxy); Assert.Less(Error(Bake(proxy), expected), 0.0001f);
                    AdjusterPlugin.Apply(clone); Assert.Less(Error(Bake(clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>()), expected), 0.0001f);
                    var animator = clone.GetComponent<Animator>();
                    foreach (var pair in basicBefore) Assert.IsTrue(AdjustmentMath.Near(pair.Value, animator.GetBoneTransform(pair.Key).localToWorldMatrix));
                }
            }
            finally { Object.DestroyImmediate(proxy.gameObject); Object.DestroyImmediate(clone); }
        }

        // Dresses the avatar the way Modular Avatar's "Setup Outfit" does: the outfit has its own copy of the armature.
        private Dictionary<HumanBodyBones, Transform> Outfit()
        {
            var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("nadena.dev.modular_avatar.core.ModularAvatarMergeArmature")).FirstOrDefault(t => t != null);
            if (type == null) Assert.Ignore("MA not installed");
            var bones = new Dictionary<HumanBodyBones, Transform>();
            var parent = new GameObject("Outfit").transform; parent.SetParent(avatar.transform, false);
            hat.transform.SetParent(parent, false);
            foreach (var bone in new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head })
            {
                var copy = new GameObject(bone + ".1").transform; copy.SetParent(parent, false);
                copy.localPosition = skeleton[bone].localPosition;
                bones.Add(bone, copy); parent = copy;
            }
            var merge = new SerializedObject(bones[HumanBodyBones.Hips].gameObject.AddComponent(type));
            merge.FindProperty("mergeTarget.referencePath").stringValue = "Hips"; merge.FindProperty("suffix").stringValue = ".1";
            merge.FindProperty("LockMode").intValue = 1; // Not locked: keep the pose this test gives the outfit.
            merge.ApplyModifiedPropertiesWithoutUndo();
            avatar.AddComponent<VRCAvatarDescriptor>(); hat.rootBone = bones[HumanBodyBones.Hips];
            return bones;
        }
        private void WearOn(params Transform[] bones)
        {
            hat.bones = bones; mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * hat.transform.localToWorldMatrix).ToArray();
            hat.localBounds = AdjustmentMath.TransformBounds(hat.rootBone.worldToLocalMatrix, mesh.bounds);
        }
        private void BuildsLikeEditor(Transform reference, HumanBodyBones follows)
        {
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position=new Vector3(0.1f, 0.03f, -0.02f), rotation=new Vector3(5, 20, 15), scale=Vector3.one * 1.25f }, out var reason), reason);
            Assert.AreSame(reference, settings.referenceBone);
            var world = reference.localToWorldMatrix * AdjustmentMath.Matrix(settings.adjustment, settings.boneLocalPivot) * reference.worldToLocalMatrix;
            var expected = Bake(hat).Select(world.MultiplyPoint3x4).ToArray();
            var basicBefore = skeleton.ToDictionary(pair => pair.Key, pair => pair.Value.localToWorldMatrix);
            var clone = Object.Instantiate(avatar);
            try
            {
                Assert.IsTrue(AvatarProcessor.ProcessAvatar(clone, AmbientPlatform.DefaultPlatform).Successful);
                var built = clone.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(r => r.name == "Hat");
                Assert.Less(Error(Bake(built), expected), 0.0001f);
                var animator = clone.GetComponent<Animator>();
                foreach (var pair in basicBefore) Assert.IsTrue(AdjustmentMath.Near(pair.Value, animator.GetBoneTransform(pair.Key).localToWorldMatrix), pair.Key.ToString());
                // The accessory must keep following the avatar's own bone.
                var bone = animator.GetBoneTransform(follows); var before = bone.localToWorldMatrix;
                bone.localRotation = Quaternion.Euler(20, -15, 10);
                var motion = bone.localToWorldMatrix * before.inverse;
                Assert.Less(Error(Bake(built), expected.Select(motion.MultiplyPoint3x4).ToArray()), 0.0001f);
            }
            finally { Object.DestroyImmediate(clone); }
        }

        [TestCase(HumanBodyBones.Neck, false)] [TestCase(HumanBodyBones.Neck, true)] [TestCase(HumanBodyBones.Hips, false)]
        public void AccessoryOnBoneMergedByModularAvatarBuildsLikeEditor(HumanBodyBones bone, bool differentPose)
        {
            var outfit = Outfit();
            // Outfit bones often have another orientation or scale than the avatar's.
            if (differentPose) { outfit[bone].localRotation = Quaternion.Euler(8, 30, -12); outfit[bone].localScale = Vector3.one * 1.1f; }
            WearOn(outfit[bone]);
            BuildsLikeEditor(outfit[bone], bone);
        }

        [TestCase(false)] [TestCase(true)]
        public void BranchesBelowBoneMergedByModularAvatarBuildLikeEditor(bool differentPose)
        {
            var outfit = Outfit(); var head = outfit[HumanBodyBones.Head];
            if (differentPose) { head.localRotation = Quaternion.Euler(8, 30, -12); head.localScale = Vector3.one * 1.1f; }
            var left = new GameObject("Ribbon_Left").transform; left.SetParent(head, false); left.localPosition = Vector3.left * 0.12f;
            var right = new GameObject("Ribbon_Right").transform; right.SetParent(head, false); right.localPosition = Vector3.right * 0.12f;
            WearOn(left, right);
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0=0, weight0=0.5f, boneIndex1=1, weight1=0.5f }, 3).ToArray();
            BuildsLikeEditor(head, HumanBodyBones.Head);
        }
    }
}
