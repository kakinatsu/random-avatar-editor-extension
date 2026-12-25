using System;
using System.Linq;
using Kakinatsu.SkinnedMeshAdjuster.Editor;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Tests
{
    public sealed class P2Tests
    {
        private GameObject avatar;
        private Transform head, root, left, right;
        private Transform[] bones;
        private Mesh mesh;
        private SkinnedMeshRenderer ribbon;
        private Settings settings;

        private static Transform Child(string name, Transform parent, Vector3 position)
        {
            var t = new GameObject(name).transform; t.SetParent(parent, false); t.localPosition = position; return t;
        }
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            avatar = new GameObject("P2 branched ribbon");
            head = Child("Head", avatar.transform, Vector3.up * 1.6f);
            root = Child("RibbonRoot", head, Vector3.up * 0.2f);
            left = Child("Left", root, new Vector3(-0.12f, 0, 0));
            right = Child("Right", root, new Vector3(0.12f, 0, 0));
            bones = new[] { left, Child("Tip", left, new Vector3(-0.1f, -0.25f, 0)), right, Child("Tip", right, new Vector3(0.1f, -0.25f, 0)) };
            ribbon = Child("Ribbon", avatar.transform, Vector3.zero).gameObject.AddComponent<SkinnedMeshRenderer>();
            mesh = new Mesh { name = "P2 mixed weights on two branches (root unweighted)" };
            mesh.vertices = new[] { new Vector3(-0.3f, 1.8f, 0), new Vector3(0, 1.8f, 0.03f), new Vector3(0.3f, 1.8f, 0),
                new Vector3(-0.3f, 1.5f, 0), new Vector3(0, 1.5f, 0.03f), new Vector3(0.3f, 1.5f, 0) };
            mesh.normals = Enumerable.Repeat(Vector3.back, 6).ToArray();
            mesh.tangents = Enumerable.Repeat(new Vector4(1, 0, 0, -1), 6).ToArray();
            mesh.uv = Enumerable.Range(0, 6).Select(i => new Vector2(i % 3 * 0.5f, i / 3)).ToArray();
            mesh.uv2 = mesh.uv; mesh.colors = Enumerable.Repeat(Color.cyan, 6).ToArray();
            mesh.subMeshCount = 2; mesh.SetTriangles(new[] { 0, 3, 1, 1, 3, 4 }, 0); mesh.SetTriangles(new[] { 1, 4, 2, 2, 4, 5 }, 1);
            mesh.boneWeights = new[] {
                Weight(0, 0.8f, 1, 0.2f), Weight(0, 0.5f, 2, 0.5f), Weight(2, 0.8f, 3, 0.2f),
                Weight(0, 0.2f, 1, 0.8f), new BoneWeight { boneIndex0=0, weight0=0.2f, boneIndex1=1, weight1=0.3f, boneIndex2=2, weight2=0.2f, boneIndex3=3, weight3=0.3f }, Weight(2, 0.2f, 3, 0.8f) };
            mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * ribbon.transform.localToWorldMatrix).ToArray();
            mesh.AddBlendShapeFrame("Bow", 100, Enumerable.Repeat(new Vector3(0.01f, 0.02f, 0.04f), 6).ToArray(), new Vector3[6], new Vector3[6]);
            mesh.RecalculateBounds(); ribbon.sharedMesh = mesh; ribbon.bones = bones; ribbon.rootBone = root;
            ribbon.localBounds = AdjustmentMath.TransformBounds(root.worldToLocalMatrix, mesh.bounds);
            settings = ribbon.gameObject.AddComponent<Settings>(); settings.target = ribbon;
            Selection.activeGameObject = ribbon.gameObject; Undo.ClearAll();
            Assert.IsTrue(AdjusterOperations.InitializePivot(settings, out var reason), reason);
            Assert.AreSame(root, settings.referenceBone);
        }
        [TearDown]
        public void TearDown()
        {
            AdjusterSession.Exit(); Selection.objects = Array.Empty<Object>(); Undo.ClearAll();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (mesh && !EditorUtility.IsPersistent(mesh)) Object.DestroyImmediate(mesh);
        }
        private static BoneWeight Weight(int a, float wa, int b, float wb) => new BoneWeight { boneIndex0=a, weight0=wa, boneIndex1=b, weight1=wb };
        private static Vector3[] Bake(SkinnedMeshRenderer renderer)
        {
            var output = new Mesh();
            try { renderer.BakeMesh(output, true); return output.vertices.Select(renderer.transform.TransformPoint).ToArray(); }
            finally { Object.DestroyImmediate(output); }
        }
        private static float Error(Vector3[] a, Vector3[] b) => a.Zip(b, Vector3.Distance).Max();
        private SkinnedMeshRenderer Proxy()
        {
            var proxy = Object.Instantiate(ribbon.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave; return proxy;
        }

        [TestCase(0, 0f)] [TestCase(1, 0f)] [TestCase(2, 0f)] [TestCase(3, 0f)]
        [TestCase(0, 65f)] [TestCase(1, 65f)] [TestCase(2, 65f)] [TestCase(3, 65f)]
        public void BranchedMixedWeightsMatchWorldGizmoPreviewAndBuild(int pose, float blend)
        {
            avatar.transform.SetPositionAndRotation(new Vector3(1, 0.3f, -2), Quaternion.Euler(6, 23, -9));
            head.localRotation = Quaternion.Euler(pose * 13, pose * 27, pose * -11);
            left.localRotation = Quaternion.Euler(15, pose * 8, -pose * 10); right.localRotation = Quaternion.Euler(-12, pose * -7, pose * 13);
            ribbon.SetBlendShapeWeight(0, blend);
            var basis = Bake(ribbon); var originalBone = root.localToWorldMatrix; var poses = mesh.bindposes;
            for (var op = 0; op < 3; op++)
            {
                settings.adjustment = Adjustment.Identity;
                Assert.IsTrue(AdjusterSession.Start(settings)); AdjusterSession.BeginDrag();
                var p = AdjusterSession.DragPivotWorld;
                var world = op == 0 ? Matrix4x4.Translate(new Vector3(0.14f, -0.05f, 0.08f)) : Matrix4x4.Translate(p) *
                    (op == 1 ? Matrix4x4.Rotate(Quaternion.AngleAxis(37, new Vector3(1, 2, -1).normalized)) : Matrix4x4.Scale(Vector3.one * 1.4f)) * Matrix4x4.Translate(-p);
                Assert.IsTrue(AdjusterSession.ApplyWorldOperation(world), AdjusterSession.LastError); AdjusterSession.FinishDrag();
                var analysis = AdjustmentAnalysis.Evaluate(settings);
                Assert.IsTrue(analysis.supported, analysis.reason); Assert.AreEqual(AdjustmentApplication.ExistingBone, analysis.application);
                var expected = basis.Select(world.MultiplyPoint3x4).ToArray(); var proxy = Proxy();
                var previewSceneCount = EditorSceneManager.previewSceneCount;
                try
                {
                    using (var node = new BranchPreviewNode(settings, proxy, analysis))
                    {
                        node.OnFrame(ribbon, proxy);
                        var error = Error(Bake(proxy), expected);
                        TestContext.WriteLine($"P2 pose={pose}, blend={blend}, op={op}, maxWorldErrorMetres={error:R}");
                        Assert.Less(error, 0.0001f); Assert.AreSame(mesh, proxy.sharedMesh);
                        var bounds = proxy.bounds; bounds.Expand(0.0001f);
                        foreach (var v in Bake(proxy)) Assert.IsTrue(bounds.Contains(v), "Preview world bounds (0.1 mm tolerance)");
                        var clone = Object.Instantiate(avatar);
                        try
                        {
                            AdjusterPlugin.Apply(clone);
                            var built = clone.transform.Find("Ribbon").GetComponent<SkinnedMeshRenderer>();
                            Assert.Less(Error(Bake(built), expected), 0.0001f); Assert.AreSame(mesh, built.sharedMesh);
                            Assert.AreEqual(avatar.GetComponentsInChildren<Transform>(true).Length, clone.GetComponentsInChildren<Transform>(true).Length);
                            Assert.IsEmpty(clone.GetComponentsInChildren<Settings>(true));
                        }
                        finally { Object.DestroyImmediate(clone); }
                        settings.enabled = false; node.OnFrame(ribbon, proxy); CollectionAssert.AreEqual(bones, proxy.bones);
                        Assert.AreSame(root, proxy.rootBone); settings.enabled = true;
                    }
                    Assert.AreEqual(previewSceneCount, EditorSceneManager.previewSceneCount);
                }
                finally { Object.DestroyImmediate(proxy.gameObject); }
                Assert.AreEqual(originalBone, root.localToWorldMatrix); CollectionAssert.AreEqual(poses, mesh.bindposes);
                Assert.AreSame(mesh, ribbon.sharedMesh); CollectionAssert.AreEqual(bones, ribbon.bones); AdjusterSession.Exit();
            }
        }

        [Test]
        public void PreviewFollowsChangingInternalPosesAndUpstreamShadowSkeleton()
        {
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position=new Vector3(0.1f, 0.03f, 0), rotation=new Vector3(10, 25, -20), scale=Vector3.one * 1.3f }, out var reason), reason);
            var clone = Object.Instantiate(avatar); var upstream = Object.Instantiate(avatar); var proxy = Proxy();
            try
            {
                AdjusterPlugin.Apply(clone);
                var built = clone.transform.Find("Ribbon").GetComponent<SkinnedMeshRenderer>();
                var upstreamRibbon = upstream.transform.Find("Ribbon").GetComponent<SkinnedMeshRenderer>();
                using (var node = new BranchPreviewNode(settings, proxy, AdjustmentAnalysis.Evaluate(settings)))
                    foreach (var angle in new[] { 0, 25, 67 })
                    {
                        foreach (var obj in new[] { avatar, clone, upstream })
                        {
                            obj.transform.localScale = new Vector3(1.1f, 0.8f, 1.3f);
                            obj.transform.Find("Head").localRotation = Quaternion.Euler(angle, angle * 0.5f, 0);
                            obj.transform.Find("Head/RibbonRoot/Left").localRotation = Quaternion.Euler(angle * -0.4f, 7, angle);
                            obj.transform.Find("Head/RibbonRoot/Right").localRotation = Quaternion.Euler(angle * 0.3f, -7, -angle);
                        }
                        proxy.bones = upstreamRibbon.bones; proxy.rootBone = upstreamRibbon.rootBone; node.OnFrame(ribbon, proxy);
                        Assert.Less(Error(Bake(proxy), Bake(built)), 0.0001f);
                        // The next frame's upstream input can differ from the saved source pose.
                        upstream.transform.position = Vector3.right * 0.7f;
                        proxy.bones = upstreamRibbon.bones; proxy.rootBone = upstreamRibbon.rootBone; node.OnFrame(ribbon, proxy);
                        Assert.Less(Error(Bake(proxy), Bake(built).Select(v => v + Vector3.right * 0.7f).ToArray()), 0.0001f);
                        upstream.transform.position = Vector3.zero;
                    }
            }
            finally { Object.DestroyImmediate(proxy.gameObject); Object.DestroyImmediate(upstream); Object.DestroyImmediate(clone); }
        }

        [TestCase(false)] [TestCase(true)]
        public void PhysBoneReferencesAndComponentsSurviveWithoutDuplication(bool externalRoot)
        {
            avatar.AddComponent<VRCAvatarDescriptor>(); avatar.AddComponent<Animator>();
            var pbType = FindType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone");
            var colliderType = FindType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider");
            var pb = (externalRoot ? Child("PhysBoneSettings", avatar.transform, Vector3.zero).gameObject : root.gameObject).AddComponent(pbType);
            var collider = Child("Collider", root, Vector3.forward * 0.1f).gameObject.AddComponent(colliderType);
            var so = new SerializedObject(pb);
            so.FindProperty("rootTransform").objectReferenceValue = externalRoot ? root : null;
            so.FindProperty("ignoreTransforms").arraySize = 1; so.FindProperty("ignoreTransforms").GetArrayElementAtIndex(0).objectReferenceValue = bones[1];
            so.FindProperty("colliders").arraySize = 1; so.FindProperty("colliders").GetArrayElementAtIndex(0).objectReferenceValue = collider;
            so.ApplyModifiedPropertiesWithoutUndo();
            var before = EditorJsonUtility.ToJson(pb);
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position=Vector3.right * 0.12f, rotation=new Vector3(10, 25, 7), scale=Vector3.one * 1.2f }, out var reason), reason);
            var analysis = AdjustmentAnalysis.Evaluate(settings); Assert.IsTrue(analysis.supported, analysis.reason);
            var clone = Object.Instantiate(avatar); var proxy = Proxy();
            try
            {
                using (var node = new BranchPreviewNode(settings, proxy, analysis))
                {
                    node.OnFrame(ribbon, proxy);
                    Assert.AreEqual(2, Object.FindObjectsOfType(pbType).Length); // original + build clone; preview has none
                    var context = AvatarProcessor.ProcessAvatar(clone, AmbientPlatform.DefaultPlatform);
                    Assert.IsTrue(context.Successful);
                    Assert.AreEqual(1, clone.GetComponentsInChildren(pbType, true).Length);
                    var builtPb = clone.GetComponentsInChildren(pbType, true).Single(); var built = new SerializedObject(builtPb);
                    // MA may normalize an implicit root to an explicit self reference.
                    var builtRoot = built.FindProperty("rootTransform").objectReferenceValue as Transform;
                    Assert.AreSame(clone.transform.Find("Head/RibbonRoot"), builtRoot ? builtRoot : ((Component)builtPb).transform);
                    Assert.AreSame(clone.transform.Find("Head/RibbonRoot/Left/Tip"), built.FindProperty("ignoreTransforms").GetArrayElementAtIndex(0).objectReferenceValue);
                    Assert.AreSame(clone.transform.Find("Head/RibbonRoot/Collider").GetComponent(colliderType), built.FindProperty("colliders").GetArrayElementAtIndex(0).objectReferenceValue);
                    Assert.IsTrue(((Behaviour)builtPb).enabled); Assert.AreEqual(1, clone.GetComponentsInChildren(colliderType, true).Length);
                }
                Assert.AreEqual(before, EditorJsonUtility.ToJson(pb));
            }
            finally { Object.DestroyImmediate(proxy.gameObject); Object.DestroyImmediate(clone); }
        }
        private static Type FindType(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);

        [Test]
        public void MultipleBranchesUnderSharedHeadMoveWithoutTouchingHeadOrFace()
        {
            left.SetParent(head, true); right.SetParent(head, true); Object.DestroyImmediate(root.gameObject);
            settings.pivotInitialized = false;
            var face = Child("Face", avatar.transform, Vector3.zero).gameObject.AddComponent<SkinnedMeshRenderer>();
            face.sharedMesh = mesh; face.bones = Enumerable.Repeat(head, 4).ToArray(); face.rootBone = head;
            Assert.IsTrue(AdjusterOperations.InitializePivot(settings, out var reason), reason); Assert.AreSame(head, settings.referenceBone);
            head.localRotation = Quaternion.Euler(18, 32, -9);
            Assert.IsTrue(AdjusterSession.Start(settings)); AdjusterSession.BeginDrag();
            var pivot = AdjusterSession.DragPivotWorld;
            var world = Matrix4x4.Translate(new Vector3(0.12f, 0.03f, -0.04f)) * Matrix4x4.Translate(pivot) *
                Matrix4x4.Rotate(Quaternion.Euler(10, 21, -15)) * Matrix4x4.Scale(Vector3.one * 1.3f) * Matrix4x4.Translate(-pivot);
            var expected = Bake(ribbon).Select(world.MultiplyPoint3x4).ToArray(); var faceBefore = Bake(face); var headBefore = head.localToWorldMatrix;
            Assert.IsTrue(AdjusterSession.ApplyWorldOperation(world), AdjusterSession.LastError); AdjusterSession.FinishDrag();
            var analysis = AdjustmentAnalysis.Evaluate(settings); Assert.IsTrue(analysis.supported, analysis.reason);
            CollectionAssert.AreEquivalent(new[] { left, right }, analysis.movingRoots);
            var proxy = Proxy(); var clone = Object.Instantiate(avatar);
            try
            {
                using (var node = new BranchPreviewNode(settings, proxy, analysis))
                {
                    node.OnFrame(ribbon, proxy); Assert.Less(Error(Bake(proxy), expected), 0.0001f);
                    AdjusterPlugin.Apply(clone);
                    Assert.Less(Error(Bake(clone.transform.Find("Ribbon").GetComponent<SkinnedMeshRenderer>()), expected), 0.0001f);
                    Assert.Less(Error(Bake(clone.transform.Find("Face").GetComponent<SkinnedMeshRenderer>()), faceBefore), 0.0001f);
                    Assert.AreEqual(headBefore, clone.transform.Find("Head").localToWorldMatrix);
                }
                Assert.AreEqual(headBefore, head.localToWorldMatrix); Assert.Less(Error(Bake(face), faceBefore), 0.0001f);
            }
            finally { Object.DestroyImmediate(proxy.gameObject); Object.DestroyImmediate(clone); }
        }

        [Test]
        public void UnusedBoneSlotsOnAnotherRendererDoNotPreventSafeBranchMovement()
        {
            var otherMesh = Object.Instantiate(mesh);
            try
            {
                otherMesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0=0, weight0=1 }, mesh.vertexCount).ToArray();
                var other = Child("Other", avatar.transform, Vector3.zero).gameObject.AddComponent<SkinnedMeshRenderer>();
                other.sharedMesh = otherMesh; other.bones = new[] { head, root, left, right }; other.rootBone = head;
                var analysis = AdjustmentAnalysis.Evaluate(settings); Assert.IsTrue(analysis.supported, analysis.reason);
                CollectionAssert.AreEqual(new[] { root }, analysis.movingRoots);
            }
            finally { Object.DestroyImmediate(otherMesh); }
        }

        [Test]
        public void DeletionRestoresProxyAndRepeatedDisposalReleasesTemporaryScene()
        {
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position=Vector3.right * 0.1f, scale=Vector3.one }, out var reason), reason);
            var proxy = Proxy(); var count = EditorSceneManager.previewSceneCount;
            var node = new BranchPreviewNode(settings, proxy, AdjustmentAnalysis.Evaluate(settings));
            try
            {
                Object.DestroyImmediate(settings); node.OnFrame(ribbon, proxy);
                CollectionAssert.AreEqual(bones, proxy.bones); Assert.AreSame(root, proxy.rootBone); Assert.AreSame(mesh, ribbon.sharedMesh);
                node.Dispose(); node.Dispose(); Assert.AreEqual(count, EditorSceneManager.previewSceneCount);
            }
            finally { node.Dispose(); Object.DestroyImmediate(proxy.gameObject); }
        }

        [Test]
        public void NonuniformOriginalRootCanRemainUntouchedWhileChildrenAreCorrected()
        {
            root.localScale = new Vector3(2, 1, 1);
            var rootBefore = root.localToWorldMatrix;
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { rotation=new Vector3(0, 0, 35), scale=Vector3.one }, out var reason), reason);
            var analysis = AdjustmentAnalysis.Evaluate(settings); CollectionAssert.AreEquivalent(new[] { left, right }, analysis.movingRoots);
            var expected = Bake(ribbon).Select((rootBefore * AdjustmentMath.Matrix(settings.adjustment, settings.boneLocalPivot) * rootBefore.inverse).MultiplyPoint3x4).ToArray();
            var proxy = Proxy(); var clone = Object.Instantiate(avatar);
            try
            {
                using (var node = new BranchPreviewNode(settings, proxy, analysis))
                {
                    node.OnFrame(ribbon, proxy); Assert.Less(Error(Bake(proxy), expected), 0.0001f);
                    AdjusterPlugin.Apply(clone); Assert.Less(Error(Bake(clone.transform.Find("Ribbon").GetComponent<SkinnedMeshRenderer>()), expected), 0.0001f);
                    Assert.AreEqual(rootBefore, clone.transform.Find("Head/RibbonRoot").localToWorldMatrix);
                }
            }
            finally { Object.DestroyImmediate(proxy.gameObject); Object.DestroyImmediate(clone); }
        }

        [TestCase(false)] [TestCase(true)]
        public void AnimatorAndVrchatPlayableLayersDetectRootTransformOverrides(bool playableLayer)
        {
            var folderName = "SMAAnimation-" + Guid.NewGuid().ToString("N"); var folder = "Assets/" + folderName;
            AssetDatabase.CreateFolder("Assets", folderName);
            try
            {
                var controller = AnimatorController.CreateAnimatorControllerAtPath(folder + "/Controller.controller");
                var clip = new AnimationClip { name="Root animation" };
                var path = AnimationUtility.CalculateTransformPath(root, avatar.transform);
                clip.SetCurve(path, typeof(Transform), "m_LocalPosition.x", AnimationCurve.Constant(0, 1, 0));
                AssetDatabase.CreateAsset(clip, folder + "/Root.anim"); controller.AddMotion(clip);
                if (playableLayer)
                {
                    var descriptor = avatar.AddComponent<VRCAvatarDescriptor>(); descriptor.customizeAnimationLayers = true;
                    descriptor.baseAnimationLayers = new[] { new VRCAvatarDescriptor.CustomAnimLayer { type=VRCAvatarDescriptor.AnimLayerType.FX, isDefault=false, animatorController=controller } };
                }
                else avatar.AddComponent<Animator>().runtimeAnimatorController = controller;
                // A weighted anchor cannot be held still while only its children move.
                ribbon.bones = bones.Concat(new[] { root }).ToArray(); mesh.bindposes = mesh.bindposes.Concat(new[] { root.worldToLocalMatrix }).ToArray();
                var weights = mesh.boneWeights; weights[0] = new BoneWeight { boneIndex0=4, weight0=1 }; mesh.boneWeights = weights;
                var analysis = AdjustmentAnalysis.Evaluate(settings); Assert.IsFalse(analysis.supported);
                StringAssert.Contains(playableLayer ? "Playable Layer" : "Animator", analysis.reason);
                Assert.IsFalse(AdjusterOperations.Set(settings, new Adjustment { position=Vector3.right * 0.1f, scale=Vector3.one }, out _));
                Assert.AreEqual(Vector3.zero, settings.adjustment.position);
                clip.ClearCurves();
                clip.SetCurve(path + "/Left/Tip", typeof(Transform), "m_LocalPosition.x", AnimationCurve.Constant(0, 1, 0));
                analysis = AdjustmentAnalysis.Evaluate(settings); Assert.IsTrue(analysis.supported, analysis.reason);
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
        public void BranchBoundsSupportMovedRootHeadRendererAndNullFrames(int frame)
        {
            ribbon.rootBone = frame == 0 ? root : frame == 1 ? head : frame == 2 ? ribbon.transform : null;
            ribbon.localBounds = AdjustmentMath.TransformBounds(AdjustmentMath.BoundsFrame(ribbon).worldToLocalMatrix, mesh.bounds);
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position=new Vector3(2, -0.3f, 0.5f), rotation=new Vector3(8, 20, 15), scale=Vector3.one * 2.1f }, out var reason), reason);
            var proxy = Proxy(); if (frame == 2) proxy.rootBone = proxy.transform;
            var clone = Object.Instantiate(avatar);
            try
            {
                using (var node = new BranchPreviewNode(settings, proxy, AdjustmentAnalysis.Evaluate(settings)))
                {
                    node.OnFrame(ribbon, proxy);
                    var bounds = proxy.bounds; bounds.Expand(0.0001f);
                    foreach (var v in Bake(proxy)) Assert.IsTrue(bounds.Contains(v));
                    AdjusterPlugin.Apply(clone);
                    var built = clone.transform.Find("Ribbon").GetComponent<SkinnedMeshRenderer>();
                    Assert.Less(Error(Bake(proxy), Bake(built)), 0.0001f);
                    bounds = built.bounds; bounds.Expand(0.0001f);
                    foreach (var v in Bake(built)) Assert.IsTrue(bounds.Contains(v));
                }
            }
            finally { Object.DestroyImmediate(proxy.gameObject); Object.DestroyImmediate(clone); }
        }

        [Test]
        public void UnsafeSharedBranchAndUnrepresentableRootTrsRejectWithoutChanges()
        {
            var other = new GameObject("Other accessory").AddComponent<SkinnedMeshRenderer>(); other.transform.SetParent(avatar.transform, false);
            other.sharedMesh = mesh; other.bones = bones;
            var analysis = AdjustmentAnalysis.Evaluate(settings); Assert.IsFalse(analysis.supported); StringAssert.Contains("別Renderer", analysis.reason);
            Assert.IsFalse(AdjusterOperations.Set(settings, new Adjustment { position=Vector3.right, scale=Vector3.one }, out _));
            Assert.AreEqual(Adjustment.Identity.position, settings.adjustment.position); Object.DestroyImmediate(other.gameObject);
            Assert.IsTrue(AdjustmentAnalysis.Evaluate(settings).supported);
            // Root itself is weighted, so it cannot be held still while moving only children.
            ribbon.bones = bones.Concat(new[] { root }).ToArray(); mesh.bindposes = mesh.bindposes.Concat(new[] { root.worldToLocalMatrix }).ToArray();
            var weights = mesh.boneWeights; weights[0] = new BoneWeight { boneIndex0=4, weight0=1 }; mesh.boneWeights = weights;
            root.localScale = new Vector3(2, 1, 1);
            Assert.IsFalse(AdjusterOperations.Set(settings, new Adjustment { rotation=new Vector3(0, 0, 45), scale=Vector3.one }, out _));
            Assert.AreEqual(Adjustment.Identity.rotation, settings.adjustment.rotation);
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position=Vector3.right * 0.1f, scale=Vector3.one * 1.2f }, out var reason), reason);
        }
    }
}
