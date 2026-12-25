using System;
using System.IO;
using System.Linq;
using Kakinatsu.SkinnedMeshAdjuster.Editor;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Tests
{
    public sealed class P0Tests
    {
        private GameObject avatar;
        private Transform head, cap;
        private SkinnedMeshRenderer hat, peer;
        private Mesh mesh;
        private Settings settings;
        private const string Temp = "Assets/SMAP0Tests";

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            avatar = new GameObject("Avatar");
            head = Child("Head", avatar.transform);
            head.localPosition = Vector3.up * 1.4f;
            cap = Child("CapRoot", head);
            cap.localPosition = Vector3.up * 0.2f;
            hat = Child("Hat", avatar.transform).gameObject.AddComponent<SkinnedMeshRenderer>();
            peer = Child("Glasses", avatar.transform).gameObject.AddComponent<SkinnedMeshRenderer>();
            mesh = new Mesh { name = "P0 synthetic hat" };
            mesh.vertices = new[] { new Vector3(-0.3f, 1.6f, 0), new Vector3(0.3f, 1.6f, 0), new Vector3(-0.3f, 1.9f, 0), new Vector3(0.3f, 1.9f, 0.03f) };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.normals = Enumerable.Repeat(Vector3.back, 4).ToArray();
            mesh.tangents = Enumerable.Repeat(new Vector4(1, 0, 0, -1), 4).ToArray();
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, 4).ToArray();
            mesh.bindposes = new[] { cap.worldToLocalMatrix * hat.transform.localToWorldMatrix };
            mesh.AddBlendShapeFrame("Puff", 100, Enumerable.Repeat(new Vector3(0.01f, 0.03f, 0.02f), 4).ToArray(), new Vector3[4], new Vector3[4]);
            mesh.RecalculateBounds();
            hat.sharedMesh = mesh; hat.bones = new[] { cap }; hat.rootBone = head;
            peer.sharedMesh = mesh; peer.bones = new[] { head }; peer.rootBone = head;
            hat.localBounds = peer.localBounds = AdjustmentMath.TransformBounds(head.worldToLocalMatrix, mesh.bounds);
            settings = hat.gameObject.AddComponent<Settings>(); settings.target = hat;
            Selection.activeGameObject = hat.gameObject;
            Undo.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            AdjusterSession.Exit();
            Selection.objects = Array.Empty<Object>();
            Undo.ClearAll();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (AssetDatabase.IsValidFolder(Temp)) AssetDatabase.DeleteAsset(Temp);
            if (mesh && !EditorUtility.IsPersistent(mesh)) Object.DestroyImmediate(mesh);
        }

        private static Transform Child(string name, Transform parent)
        { var obj = new GameObject(name); obj.transform.SetParent(parent, false); return obj.transform; }

        private static Vector3[] Bake(SkinnedMeshRenderer renderer)
        {
            var baked = new Mesh();
            try { renderer.BakeMesh(baked, true); return baked.vertices.Select(renderer.transform.TransformPoint).ToArray(); }
            finally { Object.DestroyImmediate(baked); }
        }
        private static float MaxError(Vector3[] a, Vector3[] b) => a.Zip(b, Vector3.Distance).Max();
        private void Init() => Assert.IsTrue(AdjusterOperations.InitializePivot(settings, out var reason), reason);

        [Test]
        public void AdditionIsTransactionalSilentAndUndoable()
        {
            var missing = new GameObject("No SMR");
            var before = Undo.GetCurrentGroup();
            Assert.IsEmpty(AdjusterOperations.AddMany(new[] { peer.gameObject, hat.gameObject, missing }, out var reason));
            Assert.IsNotNull(reason); Assert.IsNull(peer.GetComponent<Settings>());
            Assert.AreEqual(before, Undo.GetCurrentGroup());
            var added = AdjusterOperations.AddMany(new[] { peer.gameObject, hat.gameObject, peer.gameObject }, out reason);
            Assert.IsNull(reason); Assert.AreEqual(1, added.Length); Assert.AreSame(peer, added[0].target);
            Assert.AreEqual(Adjustment.Identity.scale, added[0].adjustment.scale);
            var count = Undo.GetCurrentGroup();
            Assert.IsEmpty(AdjusterOperations.AddMany(new[] { peer.gameObject, hat.gameObject }, out reason));
            Assert.IsNull(reason); Assert.AreEqual(count, Undo.GetCurrentGroup());
            Undo.PerformUndo(); Assert.IsNull(peer.GetComponent<Settings>()); Assert.IsNotNull(hat.GetComponent<Settings>());
            Undo.PerformRedo(); Assert.IsNotNull(peer.GetComponent<Settings>());
        }

        [Test]
        public void AddingDoesNotInitializePivotOrChangeSources()
        {
            var old = cap.localToWorldMatrix; var vertices = mesh.vertices;
            Assert.IsFalse(settings.pivotInitialized); Assert.IsNull(AdjusterSession.Target);
            Assert.IsTrue(settings.uniformScale); Assert.AreEqual(Vector3.one, settings.adjustment.scale);
            Assert.AreEqual(old, cap.localToWorldMatrix); CollectionAssert.AreEqual(vertices, mesh.vertices);
        }

        [Test]
        public void InitialPivotUsesDisplayedShapeAndIsNotRecomputed()
        {
            Init(); var pivot = settings.boneLocalPivot;
            Assert.Less(Vector3.Distance(cap.TransformPoint(pivot), new Vector3(0, 1.75f, 0.015f)), 0.0001f);
            head.localRotation = Quaternion.Euler(30, 40, 20);
            Init(); Assert.AreEqual(pivot, settings.boneLocalPivot);
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)]
        public void GizmoWorldMoveRotateScaleMatchesPosedDisplayAndBuild(int pose)
        {
            Init();
            avatar.transform.SetPositionAndRotation(new Vector3(2, 0.5f, -1), Quaternion.Euler(10, 30, 5));
            head.localRotation = Quaternion.Euler(pose * 20, pose * 35, pose * -10);
            cap.localRotation = Quaternion.Euler(7, -12, 3);
            Assert.IsTrue(AdjusterSession.Start(settings));
            var baseline = Bake(hat); var peerBefore = Bake(peer); var oldBone = cap.localToWorldMatrix;
            var sourceVertices = mesh.vertices; var sourcePoses = mesh.bindposes;
            for (var operation = 0; operation < 3; operation++)
            {
                settings.adjustment = Adjustment.Identity;
                AdjusterSession.BeginDrag();
                var pivot = AdjusterSession.DragPivotWorld;
                var a = operation == 0 ? Matrix4x4.Translate(new Vector3(0.1f, -0.05f, 0.03f)) :
                    Matrix4x4.Translate(pivot) * (operation == 1 ? Matrix4x4.Rotate(Quaternion.AngleAxis(37, new Vector3(1, 2, 3).normalized)) : Matrix4x4.Scale(Vector3.one * 1.25f)) * Matrix4x4.Translate(-pivot);
                Assert.IsTrue(AdjusterSession.ApplyWorldOperation(a), AdjusterSession.LastError);
                AdjusterSession.FinishDrag();
                var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>();
                // A proxy has no settings in NDMF; our synthetic clone must match that condition.
                Object.DestroyImmediate(proxy.GetComponent<Settings>());
                proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
                using (var node = new SingleBonePreviewNode(settings, proxy, 0))
                {
                    node.OnFrame(hat, proxy);
                    var expected = baseline.Select(a.MultiplyPoint3x4).ToArray();
                    var error = MaxError(Bake(proxy), expected);
                    TestContext.WriteLine($"pose={pose}, operation={operation}, maxWorldErrorMetres={error:R}");
                    Assert.Less(error, 0.0001f);
                    var clone = Object.Instantiate(avatar);
                    try
                    {
                        AdjusterPlugin.Apply(clone);
                        var built = clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>();
                        Assert.Less(MaxError(Bake(built), expected), 0.0001f);
                        Assert.IsEmpty(clone.GetComponentsInChildren<Settings>(true));
                    }
                    finally { Object.DestroyImmediate(clone); }
                }
                Object.DestroyImmediate(proxy.gameObject);
                Assert.AreEqual(oldBone, cap.localToWorldMatrix);
                CollectionAssert.AreEqual(sourceVertices, mesh.vertices); CollectionAssert.AreEqual(sourcePoses, mesh.bindposes);
                Assert.Less(MaxError(Bake(peer), peerBefore), 0.0001f);
            }
        }

        [TestCase(0f)] [TestCase(80f)]
        public void NumericalTrsPreviewBuildBlendshapeAndBoundsAgree(float blend)
        {
            Init(); settings.uniformScale = false;
            var value = new Adjustment { position = new Vector3(1.2f, -0.2f, 0.1f), rotation = new Vector3(15, 25, 10), scale = new Vector3(1.3f, 0.7f, 1.2f) };
            Assert.IsTrue(AdjusterOperations.Set(settings, value, out var reason), reason);
            hat.SetBlendShapeWeight(0, blend);
            var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
            using (var node = new SingleBonePreviewNode(settings, proxy, 0))
            {
                node.OnFrame(hat, proxy);
                var clone = Object.Instantiate(avatar);
                try
                {
                    AdjusterPlugin.Apply(clone);
                    var built = clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>();
                    Assert.Less(MaxError(Bake(proxy), Bake(built)), 0.0001f);
                    Assert.AreEqual(hat.sharedMesh, built.sharedMesh);
                    foreach (var world in Bake(proxy))
                    {
                        var bounds = proxy.localBounds; bounds.Expand(0.0001f);
                        Assert.IsTrue(bounds.Contains(AdjustmentMath.BoundsFrame(proxy).InverseTransformPoint(world)));
                        var worldBounds = proxy.bounds; worldBounds.Expand(0.0001f);
                        Assert.IsTrue(worldBounds.Contains(world), "Native world culling bounds must contain the visible vertex.");
                    }
                    Assert.AreEqual("Puff", proxy.sharedMesh.GetBlendShapeName(0));
                    CollectionAssert.AreEqual(mesh.uv, proxy.sharedMesh.uv);
                    CollectionAssert.AreEqual(mesh.triangles, proxy.sharedMesh.triangles);
                }
                finally { Object.DestroyImmediate(clone); }
            }
            Assert.AreSame(mesh, proxy.sharedMesh);
            Object.DestroyImmediate(proxy.gameObject);
        }

        [Test]
        public void SharedBoneIsIndependentButUntouchedExternalReferencesAndCollidersAreAllowed()
        {
            peer.bones = new[] { cap };
            var original = cap.localToWorldMatrix;
            Assert.IsTrue(AdjustmentAnalysis.Evaluate(settings).supported);
            Assert.AreEqual(AdjustmentApplication.IndependentMesh, AdjustmentAnalysis.Evaluate(settings).application);
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position = Vector3.right, scale = Vector3.one }, out _));
            Assert.AreEqual(original, cap.localToWorldMatrix); Assert.AreEqual(Vector3.right, settings.adjustment.position);
            peer.bones = new[] { head };
            var constraint = avatar.AddComponent<ParentConstraint>();
            constraint.AddSource(new ConstraintSource { sourceTransform = cap, weight = 1 });
            Assert.AreEqual(AdjustmentApplication.ExistingBone, AdjustmentAnalysis.Evaluate(settings).application);
            Assert.AreSame(cap, constraint.GetSource(0).sourceTransform);
            Object.DestroyImmediate(constraint);
            var collider = cap.gameObject.AddComponent<BoxCollider>();
            Assert.AreEqual(AdjustmentApplication.ExistingBone, AdjustmentAnalysis.Evaluate(settings).application);
            Object.DestroyImmediate(collider);
            Assert.IsTrue(AdjustmentAnalysis.Evaluate(settings).supported);
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
        public void RootBoneBoundsUseTheCorrectFrameAtPreviewAndBuild(int frame)
        {
            hat.rootBone = frame == 0 ? head : frame == 1 ? cap : frame == 2 ? hat.transform : null;
            hat.localBounds = AdjustmentMath.TransformBounds(AdjustmentMath.BoundsFrame(hat).worldToLocalMatrix * hat.transform.localToWorldMatrix, mesh.bounds);
            Init(); settings.adjustment = new Adjustment { position = new Vector3(2, 0.3f, -0.2f), rotation = new Vector3(0, 0, 20), scale = Vector3.one * 1.4f };
            var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
            if (frame == 2) proxy.rootBone = proxy.transform;
            using (var node = new SingleBonePreviewNode(settings, proxy, 0))
            {
                node.OnFrame(hat, proxy);
                var bounds = proxy.bounds; bounds.Expand(0.0001f);
                foreach (var v in Bake(proxy)) Assert.IsTrue(bounds.Contains(v), "Preview world bounds");
                var clone = Object.Instantiate(avatar);
                try
                {
                    AdjusterPlugin.Apply(clone);
                    var built = clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>();
                    bounds = built.bounds; bounds.Expand(0.0001f);
                    foreach (var v in Bake(built)) Assert.IsTrue(bounds.Contains(v), "Build world bounds");
                }
                finally { Object.DestroyImmediate(clone); }
            }
            Object.DestroyImmediate(proxy.gameObject);
        }

        [Test]
        public void InvalidScaleIsRejectedAndBoneShearUsesIndependentCorrection()
        {
            Init(); var original = settings.adjustment;
            foreach (var scale in new[] { Vector3.zero, -Vector3.one, new Vector3(float.NaN, 1, 1), new Vector3(float.PositiveInfinity, 1, 1) })
            {
                var value = original; value.scale = scale;
                Assert.IsFalse(AdjusterOperations.Set(settings, value, out _)); Assert.AreEqual(original.scale, settings.adjustment.scale);
            }
            cap.localScale = new Vector3(2, 1, 1);
            var rotated = original; rotated.rotation = new Vector3(0, 0, 35);
            Assert.IsTrue(AdjusterOperations.Set(settings, rotated, out _));
            Assert.AreEqual(AdjustmentApplication.IndependentMesh, AdjustmentAnalysis.Evaluate(settings).application);
            Assert.AreEqual(rotated.rotation, settings.adjustment.rotation);
        }

        [Test]
        public void PreviewAcceptsNdmfShadowBoneIdentityWithoutDiscardingTheCorrection()
        {
            Init(); settings.adjustment = new Adjustment { position = Vector3.right * 0.2f, scale = Vector3.one };
            var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
            var shadow = new GameObject("Synthetic NDMF shadow bone").transform;
            shadow.gameObject.hideFlags = HideFlags.HideAndDontSave;
            shadow.SetPositionAndRotation(cap.position, cap.rotation); shadow.localScale = cap.lossyScale;
            proxy.bones = new[] { shadow };
            try
            {
                using (var node = new SingleBonePreviewNode(settings, proxy, 0))
                {
                    proxy.sharedMesh = mesh; // NDMF's per-frame CopySerializedIfDifferent.
                    node.OnFrame(hat, proxy);
                    Assert.AreNotSame(mesh, proxy.sharedMesh);
                    Assert.Less(MaxError(Bake(proxy), Bake(hat).Select(v => v + Vector3.right * 0.2f).ToArray()), 0.0001f);
                }
            }
            finally { Object.DestroyImmediate(shadow.gameObject); Object.DestroyImmediate(proxy.gameObject); }
        }

        [Test]
        public void CancelDragCancelEditUndoAndToolExitHaveDistinctResults()
        {
            Init(); Assert.IsTrue(AdjusterSession.Start(settings));
            AdjusterSession.BeginDrag(); Assert.IsTrue(AdjusterSession.ApplyWorldOperation(Matrix4x4.Translate(Vector3.right * 0.1f)));
            AdjusterSession.FinishDrag(); Undo.FlushUndoRecordObjects();
            var first = settings.adjustment;
            Undo.PerformUndo(); Assert.Less(settings.adjustment.position.magnitude, 0.0001f);
            Undo.PerformRedo(); Assert.Less(Vector3.Distance(first.position, settings.adjustment.position), 0.0001f);
            AdjusterSession.BeginDrag(); AdjusterSession.ApplyWorldOperation(Matrix4x4.Translate(Vector3.up * 0.2f));
            AdjusterSession.CancelDrag(); Assert.AreEqual(first.position, settings.adjustment.position);
            AdjusterSession.CancelEdit(); Assert.AreEqual(Vector3.zero, settings.adjustment.position); Assert.IsNull(AdjusterSession.Target);
            Assert.AreEqual(typeof(GameObjectToolContext), ToolManager.activeContextType);
        }

        [Test]
        public void DisabledAndDeletedSettingsRestoreOnlyTheProxyAndDoNotApplyAtBuild()
        {
            Init(); settings.adjustment = new Adjustment { position = Vector3.right * 0.2f, scale = Vector3.one };
            var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
            using (var node = new SingleBonePreviewNode(settings, proxy, 0))
            {
                settings.enabled = false; node.OnFrame(hat, proxy); Assert.AreSame(mesh, proxy.sharedMesh);
                var clone = Object.Instantiate(avatar);
                try { AdjusterPlugin.Apply(clone); Assert.Less(MaxError(Bake(clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>()), Bake(hat)), 0.0001f); }
                finally { Object.DestroyImmediate(clone); }
                Object.DestroyImmediate(settings); node.OnFrame(hat, proxy); Assert.AreSame(mesh, proxy.sharedMesh);
            }
            Object.DestroyImmediate(proxy.gameObject); Assert.AreSame(mesh, hat.sharedMesh);
        }

        [Test]
        public void PrefabInstanceAndSceneRoundTripKeepSettingsAndSourceAssets()
        {
            AssetDatabase.CreateFolder("Assets", "SMAP0Tests");
            AssetDatabase.CreateAsset(mesh, Temp + "/Mesh.asset");
            Object.DestroyImmediate(settings);
            var prefab = PrefabUtility.SaveAsPrefabAsset(avatar, Temp + "/Hat.prefab");
            var originalBytes = File.ReadAllBytes(Temp + "/Hat.prefab");
            Object.DestroyImmediate(avatar);
            avatar = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            hat = avatar.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>();
            settings = AdjusterOperations.AddMany(new[] { hat.gameObject }, out var reason).Single();
            Assert.IsNull(reason); Init();
            var value = new Adjustment { position = new Vector3(0.1f, 0.2f, -0.05f), rotation = new Vector3(10, 20, 30), scale = Vector3.one * 1.2f };
            Assert.IsTrue(AdjusterOperations.Set(settings, value, out reason), reason);
            var pivot = settings.boneLocalPivot;
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), Temp + "/Scene.unity");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.OpenScene(Temp + "/Scene.unity");
            settings = Object.FindObjectOfType<Settings>();
            Assert.AreEqual(value.position, settings.adjustment.position); Assert.AreEqual(pivot, settings.boneLocalPivot);
            Assert.AreEqual(PrefabInstanceStatus.Connected, PrefabUtility.GetPrefabInstanceStatus(settings.gameObject));
            Assert.IsTrue(PrefabUtility.IsAddedComponentOverride(settings)); Assert.IsNull(AdjusterSession.Target);
            Assert.AreSame(AssetDatabase.LoadAssetAtPath<Mesh>(Temp + "/Mesh.asset"), settings.target.sharedMesh);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(Temp + "/Hat.prefab"));
        }

        [Test]
        public void ActualNdmfPipelineAdjustsBuildCopyAndStripsSettings()
        {
            Init(); avatar.AddComponent<VRCAvatarDescriptor>(); avatar.AddComponent<Animator>();
            settings.adjustment = new Adjustment { position = new Vector3(0.15f, 0.04f, 0), scale = Vector3.one * 1.1f };
            var source = cap.localToWorldMatrix;
            var clone = Object.Instantiate(avatar);
            try
            {
                var context = AvatarProcessor.ProcessAvatar(clone, AmbientPlatform.DefaultPlatform);
                Assert.IsTrue(context.Successful);
                Assert.IsEmpty(clone.GetComponentsInChildren<Settings>(true)); Assert.IsNotNull(settings);
                Assert.AreEqual(source, cap.localToWorldMatrix);
                var expectedClone = Object.Instantiate(avatar);
                try
                {
                    AdjusterPlugin.Apply(expectedClone);
                    Assert.Less(MaxError(Bake(clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>()), Bake(expectedClone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>())), 0.0001f);
                }
                finally { Object.DestroyImmediate(expectedClone); }
                var firstBuild = Bake(clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>());
                AdjusterPlugin.Apply(clone);
                Assert.Less(MaxError(firstBuild, Bake(clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>())), 0.0001f);
            }
            finally { Object.DestroyImmediate(clone); }
        }

        [TestCase(1.3f, 1.3f, false)] [TestCase(1.2f, 0.8f, false)] [TestCase(1.3f, 1.3f, true)] [TestCase(1.2f, 0.8f, true)]
        public void MaScaleAdjusterOnSameBoneBuildsLikePreview(float x, float y, bool sharedBone)
        {
            var scaleType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("nadena.dev.modular_avatar.core.ModularAvatarScaleAdjuster")).FirstOrDefault(t => t != null);
            if (scaleType == null) Assert.Ignore("MA not installed");
            if (sharedBone) peer.bones = new[] { cap };
            Init(); avatar.AddComponent<VRCAvatarDescriptor>(); avatar.AddComponent<Animator>();
            head.localRotation = Quaternion.Euler(10, 25, -5);
            var boneScale = new Vector3(x, y, 1.1f);
            var adjuster = new SerializedObject(cap.gameObject.AddComponent(scaleType));
            adjuster.FindProperty("m_Scale").vector3Value = boneScale; adjuster.ApplyModifiedPropertiesWithoutUndo();
            settings.adjustment = new Adjustment { position = new Vector3(0.15f, 0.04f, 0), rotation = new Vector3(5, 20, 10), scale = Vector3.one * 1.1f };
            var frame = cap.localToWorldMatrix * Matrix4x4.Scale(boneScale);
            Vector3[] Skin(Matrix4x4 correction) => mesh.vertices.Select((frame * correction * mesh.bindposes[0]).MultiplyPoint3x4).ToArray();
            var expected = Skin(AdjustmentMath.Matrix(settings.adjustment, settings.boneLocalPivot)); var expectedPeer = Skin(Matrix4x4.identity);
            // The preview's proxy receives the same scaled bone from Modular Avatar's own preview.
            var previewBone = Child("Scaled preview bone", cap); previewBone.localScale = boneScale;
            var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.bones = new[] { previewBone };
            try
            {
                using (var node = new SingleBonePreviewNode(settings, proxy, 0)) { node.OnFrame(hat, proxy); Assert.Less(MaxError(Bake(proxy), expected), 0.0001f); }
            }
            finally { Object.DestroyImmediate(proxy.gameObject); Object.DestroyImmediate(previewBone.gameObject); }
            var clone = Object.Instantiate(avatar);
            try
            {
                var context = AvatarProcessor.ProcessAvatar(clone, AmbientPlatform.DefaultPlatform);
                Assert.IsTrue(context.Successful);
                Assert.Less(MaxError(Bake(clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>()), expected), 0.0001f);
                if (sharedBone) Assert.Less(MaxError(Bake(clone.transform.Find("Glasses").GetComponent<SkinnedMeshRenderer>()), expectedPeer), 0.0001f);
            }
            finally { Object.DestroyImmediate(clone); }
        }
    }
}
