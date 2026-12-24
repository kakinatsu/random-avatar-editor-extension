using System;
using System.IO;
using System.Linq;
using Kakinatsu.VirtualPivot.Build;
using Kakinatsu.VirtualPivot.Editor;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

namespace Kakinatsu.VirtualPivot.Tests
{
    public class VirtualPivotTests
    {
        private const string TempFolder = "Assets/VirtualPivotTestTemp";
        private GameObject root;
        private GameObject item;
        private VirtualPivot pivot;
        private Scene scene;

        [SetUp]
        public void SetUp()
        {
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SceneManager.SetActiveScene(scene);
            root = new GameObject("Parent");
            item = new GameObject("Accessory");
            item.transform.SetParent(root.transform, false);
            pivot = item.AddComponent<VirtualPivot>();
            pivot.localPivotPosition = new Vector3(2, -1, 0.5f);
            Selection.activeGameObject = item;
            Undo.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            VirtualPivotSession.Exit();
            Selection.objects = Array.Empty<Object>();
            Undo.ClearAll();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (AssetDatabase.IsValidFolder(TempFolder)) AssetDatabase.DeleteAsset(TempFolder);
        }

        private static void Near(Vector3 actual, Vector3 expected, float tolerance = 0.0002f)
        {
            Assert.Less(Vector3.Distance(actual, expected), tolerance);
        }

        [Test]
        public void EditPivotUnderTransformedParentLeavesObjectAndChildUnchanged()
        {
            root.transform.SetPositionAndRotation(new Vector3(3, 4, 5), Quaternion.Euler(15, 40, 5));
            root.transform.localScale = new Vector3(2, 0.5f, 3);
            var mesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
            mesh.transform.SetParent(item.transform, false);
            var before = item.transform.localToWorldMatrix;
            var childBefore = mesh.transform.localToWorldMatrix;
            var requested = new Vector3(-2, 3, 1);
            VirtualPivotOperations.SetPivotWorldPosition(pivot, requested);
            Assert.AreEqual(before, item.transform.localToWorldMatrix);
            Assert.AreEqual(childBefore, mesh.transform.localToWorldMatrix);
            Near(item.transform.TransformPoint(pivot.localPivotPosition), requested);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FullRotationKeepsPivotAndRestoresPose(bool scaledParent)
        {
            root.transform.SetPositionAndRotation(new Vector3(3, -2, 5), Quaternion.Euler(25, 10, 30));
            if (scaledParent) root.transform.localScale = new Vector3(2, 0.5f, -3);
            item.transform.SetLocalPositionAndRotation(new Vector3(1, 2, 3), Quaternion.Euler(15, 35, 10));
            item.transform.localScale = new Vector3(0.7f, 2, 1);
            var initialPosition = item.transform.position;
            var initialRotation = item.transform.rotation;
            var initialScale = item.transform.localScale;
            var localPivot = pivot.localPivotPosition;
            var worldPivot = item.transform.TransformPoint(localPivot);
            for (int degrees = 1; degrees <= 360; degrees++)
            {
                VirtualPivotOperations.RotateAroundPivot(pivot,
                    Quaternion.AngleAxis(degrees, new Vector3(1, 2, 3).normalized) * initialRotation, worldPivot);
                Near(item.transform.TransformPoint(localPivot), worldPivot);
            }
            Near(item.transform.position, initialPosition);
            Assert.Less(Quaternion.Angle(item.transform.rotation, initialRotation), 0.01f);
            Assert.AreEqual(localPivot, pivot.localPivotPosition);
            Assert.AreEqual(initialScale, item.transform.localScale);
        }

        [Test]
        public void MoveUsesWorldDeltaAndLeavesPivotAndRotationAlone()
        {
            root.transform.localScale = new Vector3(2, 3, 0.5f);
            var local = pivot.localPivotPosition;
            var rotation = item.transform.rotation;
            var start = item.transform.position;
            var world = item.transform.TransformPoint(local);
            var delta = new Vector3(0.3f, -2, 7);
            VirtualPivotOperations.MovePivotTo(pivot, world + delta);
            Near(item.transform.position, start + delta);
            Assert.AreEqual(local, pivot.localPivotPosition);
            Assert.AreEqual(rotation, item.transform.rotation);
        }

        [Test]
        public void RendererBoundsIncludeChildrenAndNoRendererDefaultsToOrigin()
        {
            Assert.AreEqual(Vector3.zero, VirtualPivotOperations.InitialLocalPivot(item.transform));
            item.transform.position = new Vector3(10, 20, 30);
            var a = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
            a.transform.SetParent(item.transform, false);
            b.transform.SetParent(item.transform, false);
            a.transform.localPosition = new Vector3(2, 0, 0);
            b.transform.localPosition = new Vector3(6, 0, 0);
            Near(VirtualPivotOperations.InitialLocalPivot(item.transform), new Vector3(4, 0, 0));
        }

        [Test]
        public void AddingIsIdempotentAndDoesNotEnableMode()
        {
            Object.DestroyImmediate(pivot);
            pivot = VirtualPivotOperations.Add(item);
            Assert.AreSame(pivot, VirtualPivotOperations.Add(item));
            Assert.AreEqual(1, item.GetComponents<VirtualPivot>().Length);
            Assert.AreEqual(VirtualPivotMode.None, VirtualPivotSession.Mode);
            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();
            Assert.IsNull(item.GetComponent<VirtualPivot>());
            Undo.PerformRedo();
            Assert.IsNotNull(item.GetComponent<VirtualPivot>());
        }

        [Test]
        public void HierarchyMenuAddsOnceWithoutChangingHierarchyOrEnablingMode()
        {
            Object.DestroyImmediate(pivot);
            int childCount = root.GetComponentsInChildren<Transform>(true).Length;
            Assert.IsTrue(EditorApplication.ExecuteMenuItem("GameObject/kakinatsu/Virtual Pivot/仮想Pivotを追加"));
            Assert.IsTrue(EditorApplication.ExecuteMenuItem("GameObject/kakinatsu/Virtual Pivot/仮想Pivotを追加"));
            Assert.AreEqual(1, item.GetComponents<VirtualPivot>().Length);
            Assert.AreEqual(childCount, root.GetComponentsInChildren<Transform>(true).Length);
            Assert.AreSame(root.transform, item.transform.parent);
            Assert.AreEqual(VirtualPivotMode.None, VirtualPivotSession.Mode);
        }

        [Test]
        public void EditAndTransformDragsUndoAndRedoAsSeparateOperations()
        {
            var originalPivot = pivot.localPivotPosition;
            Assert.IsTrue(VirtualPivotSession.Activate(pivot, VirtualPivotMode.Edit));
            for (int i = 1; i <= 3; i++)
            {
                VirtualPivotSession.RecordChange();
                pivot.localPivotPosition = Vector3.one * i;
                Undo.FlushUndoRecordObjects();
            }
            VirtualPivotSession.FinishDrag();
            Undo.PerformUndo();
            Assert.AreEqual(originalPivot, pivot.localPivotPosition);
            Undo.PerformRedo();
            Assert.AreEqual(Vector3.one * 3, pivot.localPivotPosition);
            VirtualPivotSession.Activate(pivot, VirtualPivotMode.Use);
            var start = item.transform.position;
            VirtualPivotSession.RecordChange();
            VirtualPivotOperations.MovePivotTo(pivot, item.transform.TransformPoint(pivot.localPivotPosition) + Vector3.right);
            VirtualPivotSession.FinishDrag();
            Undo.PerformUndo();
            Near(item.transform.position, start);
            Undo.PerformRedo();
            Near(item.transform.position, start + Vector3.right);
        }

        [Test]
        public void SelectionChangeAndScaleReturnToStandardTools()
        {
            Assert.IsTrue(VirtualPivotSession.Activate(pivot, VirtualPivotMode.Use));
            Assert.AreEqual(typeof(MoveVirtualPivotTool), ToolManager.activeToolType);
            Tools.current = Tool.Rotate;
            VirtualPivotSession.CheckState();
            Assert.AreEqual(typeof(RotateVirtualPivotTool), ToolManager.activeToolType);
            Assert.AreEqual(VirtualPivotMode.Use, VirtualPivotSession.Mode);
            Tools.current = Tool.Scale;
            VirtualPivotSession.CheckState();
            Assert.AreEqual(typeof(GameObjectToolContext), ToolManager.activeContextType);
            Assert.AreEqual(Tool.Scale, Tools.current);
            Assert.AreEqual(VirtualPivotMode.None, VirtualPivotSession.Mode);
            VirtualPivotSession.Activate(pivot, VirtualPivotMode.Edit);
            Selection.activeGameObject = root;
            VirtualPivotSession.CheckState();
            Assert.AreEqual(VirtualPivotMode.None, VirtualPivotSession.Mode);
            Assert.AreNotEqual(typeof(EditVirtualPivotTool), ToolManager.activeToolType);
        }

        [Test]
        public void DisabledOrDeletedComponentEndsModeWithoutRevertingTransform()
        {
            VirtualPivotSession.Activate(pivot, VirtualPivotMode.Use);
            item.transform.position = Vector3.one * 4;
            pivot.enabled = false;
            VirtualPivotSession.CheckState();
            Assert.AreEqual(VirtualPivotMode.None, VirtualPivotSession.Mode);
            pivot.enabled = true;
            VirtualPivotSession.Activate(pivot, VirtualPivotMode.Use);
            Object.DestroyImmediate(pivot);
            VirtualPivotSession.CheckState();
            Assert.AreEqual(VirtualPivotMode.None, VirtualPivotSession.Mode);
            Assert.AreEqual(Vector3.one * 4, item.transform.position);
        }

        [Test]
        public void PrefabAssetIsRejectedAndInstanceChangesPersistWithoutAssetWrites()
        {
            AssetDatabase.CreateFolder("Assets", "VirtualPivotTestTemp");
            Object.DestroyImmediate(pivot);
            var path = TempFolder + "/Accessory.prefab";
            var asset = PrefabUtility.SaveAsPrefabAsset(item, path);
            var original = File.ReadAllBytes(path);
            Assert.IsFalse(VirtualPivotOperations.CanEdit(asset, out _));
            Object.DestroyImmediate(item);
            item = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
            Selection.activeGameObject = item;
            pivot = VirtualPivotOperations.Add(item);
            Undo.RecordObject(pivot, "Set Pivot");
            pivot.localPivotPosition = new Vector3(2, 3, 4);
            VirtualPivotOperations.SaveChange(pivot);
            Undo.RecordObject(item.transform, "Move");
            item.transform.position = new Vector3(5, 6, 7);
            VirtualPivotOperations.SaveChange(item.transform);
            var scenePath = TempFolder + "/Saved.unity";
            EditorSceneManager.SaveScene(scene, scenePath);
            scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            SceneManager.SetActiveScene(scene);
            item = Array.Find(scene.GetRootGameObjects(), go => go.name == "Accessory");
            pivot = item.GetComponent<VirtualPivot>();
            Assert.AreEqual(new Vector3(2, 3, 4), pivot.localPivotPosition);
            Near(item.transform.position, new Vector3(5, 6, 7));
            Assert.IsTrue(PrefabUtility.IsPartOfPrefabInstance(item));
            Assert.AreEqual(VirtualPivotMode.None, VirtualPivotSession.Mode);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        }

        [Test]
        public void NdmfPipelineRemovesOnlySettingsFromBuildCopyIncludingInactiveChildren()
        {
            root.AddComponent<VRCAvatarDescriptor>();
            root.AddComponent<VirtualPivot>().localPivotPosition = Vector3.one;
            item.SetActive(false);
            var collider = item.AddComponent<BoxCollider>();
            item.transform.position = new Vector3(5, 2, 3);
            var clone = Object.Instantiate(root);
            try
            {
                AvatarProcessor.ProcessAvatar(clone);
                Assert.IsEmpty(clone.GetComponentsInChildren<VirtualPivot>(true));
                Assert.AreEqual(2, root.GetComponentsInChildren<VirtualPivot>(true).Length);
                Assert.IsNotNull(collider);
                var child = clone.transform.Find("Accessory");
                Assert.IsNotNull(child);
                Assert.IsNotNull(child.GetComponent<BoxCollider>());
                Near(child.position, item.transform.position);
            }
            finally { Object.DestroyImmediate(clone); }
        }

        [Test]
        public void AaoRunsAfterCleanupWithoutVirtualPivotWarnings()
        {
            Type traceType = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                traceType = traceType ?? assembly.GetType("Anatawa12.AvatarOptimizer.TraceAndOptimize");
            if (traceType == null) Assert.Ignore("AAO is not installed; this integration check is optional.");
            root.AddComponent<VRCAvatarDescriptor>();
            root.AddComponent<Animator>();
            root.AddComponent(traceType);
            var clone = Object.Instantiate(root);
            BuildOrderProbe.Enabled = true;
            BuildOrderProbe.SettingsBeforeAao = -1;
            try
            {
                var context = AvatarProcessor.ProcessAvatar(clone, AmbientPlatform.DefaultPlatform);
                Assert.IsTrue(context.Successful, string.Join("\n", context.ErrorReport.Errors.Select(e => e.TheError.ToMessage())));
                Assert.AreEqual(0, BuildOrderProbe.SettingsBeforeAao);
                foreach (var error in context.ErrorReport.Errors)
                {
                    StringAssert.DoesNotContain("VirtualPivot", error.TheError.ToMessage());
                    StringAssert.DoesNotContain("Virtual Pivot", error.TheError.ToMessage());
                }
                Assert.IsEmpty(clone.GetComponentsInChildren<VirtualPivot>(true));
                Assert.IsNotNull(item.GetComponent<VirtualPivot>());
            }
            finally
            {
                BuildOrderProbe.Enabled = false;
                Object.DestroyImmediate(clone);
            }
        }

        [Test]
        public void SkinnedMeshWithDescendantBoneFollowsRotatedHierarchy()
        {
            var bone = new GameObject("Bone").transform;
            bone.SetParent(item.transform, false);
            var mesh = new Mesh();
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.boneWeights = new[] {
                new BoneWeight { boneIndex0 = 0, weight0 = 1 },
                new BoneWeight { boneIndex0 = 0, weight0 = 1 },
                new BoneWeight { boneIndex0 = 0, weight0 = 1 } };
            var renderer = item.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { bone };
            renderer.rootBone = bone;
            var bakedBefore = new Mesh();
            var bakedAfter = new Mesh();
            try
            {
                renderer.BakeMesh(bakedBefore);
                var first = item.transform.TransformPoint(bakedBefore.vertices[1]);
                var center = item.transform.TransformPoint(pivot.localPivotPosition);
                var rotation = Quaternion.Euler(0, 90, 0);
                VirtualPivotOperations.RotateAroundPivot(pivot, rotation, center);
                renderer.BakeMesh(bakedAfter);
                Near(item.transform.TransformPoint(bakedAfter.vertices[1]), center + rotation * (first - center));
            }
            finally
            {
                Object.DestroyImmediate(bakedBefore);
                Object.DestroyImmediate(bakedAfter);
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
