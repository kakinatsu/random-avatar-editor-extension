using System;
using System.IO;
using Kakinatsu.VirtualPivot.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Kakinatsu.VirtualPivot.Tests
{
    public class VirtualPivotSettingsTests
    {
        private MultipleRotationMode originalMode;
        private byte[] originalFile;
        private const string ScenePath = "Assets/VirtualPivotSettingsTestScene.unity";

        [OneTimeSetUp]
        public void PreserveSettings()
        {
            originalMode = VirtualPivotProjectSettings.RotationMode;
            if (File.Exists(VirtualPivotProjectSettings.SettingsFile))
                originalFile = File.ReadAllBytes(VirtualPivotProjectSettings.SettingsFile);
        }

        [OneTimeTearDown]
        public void RestoreSettings()
        {
            VirtualPivotSession.Exit();
            var serialized = new SerializedObject(VirtualPivotProjectSettings.instance);
            serialized.FindProperty("multipleRotationMode").intValue = (int)originalMode;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            if (originalFile == null) File.Delete(VirtualPivotProjectSettings.SettingsFile);
            else File.WriteAllBytes(VirtualPivotProjectSettings.SettingsFile, originalFile);
        }

        [SetUp]
        public void SetUp()
        {
            VirtualPivotSession.Exit();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            VirtualPivotProjectSettings.TrySetRotationMode(MultipleRotationMode.Group);
            Tools.current = Tool.Move;
            Undo.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            VirtualPivotSession.Exit();
            Selection.objects = Array.Empty<Object>();
            Undo.ClearAll();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (File.Exists(ScenePath)) AssetDatabase.DeleteAsset(ScenePath);
        }

        private static VirtualPivot Make(string name, Vector3 position, Vector3 localPivot)
        {
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(10, position.x * 12, -20));
            var pivot = go.AddComponent<VirtualPivot>(); pivot.localPivotPosition = localPivot;
            return pivot;
        }

        private static void Near(Vector3 actual, Vector3 expected)
        {
            Assert.Less(Vector3.Distance(actual, expected), 0.0003f);
        }

        [Test]
        public void SharedSettingChangesOnlyProjectFileAndKeepsActiveToolAndSceneUnchanged()
        {
            var a = Make("A", Vector3.left * 3, Vector3.up);
            var b = Make("B", Vector3.right * 6, Vector3.forward);
            Selection.objects = new Object[] { a.gameObject, b.gameObject };
            Assert.IsTrue(VirtualPivotSession.Activate(a, VirtualPivotMode.Use));
            Tools.current = Tool.Rotate;
            Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), ScenePath));
            var beforeA = a.transform.localToWorldMatrix; var beforeB = b.transform.localToWorldMatrix;
            var pivotMode = Tools.pivotMode;
            int undoGroup = Undo.GetCurrentGroup();
            Assert.IsTrue(VirtualPivotProjectSettings.TrySetRotationMode(MultipleRotationMode.IndividualPivots));
            Assert.IsTrue(File.Exists(VirtualPivotProjectSettings.SettingsFile));
            StringAssert.Contains("multipleRotationMode: 1", File.ReadAllText(VirtualPivotProjectSettings.SettingsFile));
            Assert.AreEqual(beforeA, a.transform.localToWorldMatrix);
            Assert.AreEqual(beforeB, b.transform.localToWorldMatrix);
            Assert.AreEqual(Vector3.up, a.localPivotPosition);
            Assert.AreEqual(Vector3.forward, b.localPivotPosition);
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty);
            Assert.AreEqual(undoGroup, Undo.GetCurrentGroup());
            Assert.AreEqual(pivotMode, Tools.pivotMode);
            Assert.AreEqual(VirtualPivotMode.Use, VirtualPivotSession.Mode);
            Assert.AreEqual(typeof(RotateVirtualPivotTool), ToolManager.activeToolType);
            Assert.IsNull(new SerializedObject(a).FindProperty("multipleRotationMode"));
            Assert.IsNotNull(VirtualPivotProjectSettings.instance);
        }

        [Test]
        public void SettingCannotChangeDuringDragAndAppliesToNextDrag()
        {
            var a = Make("A", Vector3.left * 4, Vector3.up);
            var b = Make("B", Vector3.right * 6, Vector3.forward);
            Selection.objects = new Object[] { a.gameObject, b.gameObject };
            Tools.pivotMode = PivotMode.Pivot; Tools.pivotRotation = PivotRotation.Local;
            Assert.IsTrue(VirtualPivotSession.Activate(a, VirtualPivotMode.Use));
            var aPivot = a.transform.TransformPoint(a.localPivotPosition);
            var bPivot = b.transform.TransformPoint(b.localPivotPosition);
            var aRotation = a.transform.rotation; var bRotation = b.transform.rotation;
            VirtualPivotSession.BeginDrag();
            var center = VirtualPivotSession.Drag.HandlePosition;
            var frame = VirtualPivotSession.Drag.HandleRotation;
            Assert.IsFalse(VirtualPivotProjectSettings.TrySetRotationMode(MultipleRotationMode.IndividualPivots));
            Assert.AreEqual(MultipleRotationMode.Group, VirtualPivotProjectSettings.RotationMode);
            var rotation = frame * Quaternion.AngleAxis(55, Vector3.up);
            var delta = rotation * Quaternion.Inverse(frame);
            VirtualPivotSession.RecordChange();
            VirtualPivotSession.Drag.RotateTo(rotation);
            Near(a.transform.TransformPoint(a.localPivotPosition), center + delta * (aPivot - center));
            Near(b.transform.TransformPoint(b.localPivotPosition), center + delta * (bPivot - center));
            Assert.Less(Quaternion.Angle(a.transform.rotation, delta * aRotation), 0.02f);
            Assert.Less(Quaternion.Angle(b.transform.rotation, delta * bRotation), 0.02f);
            Assert.Less(Quaternion.Angle(Quaternion.Inverse(a.transform.rotation) * b.transform.rotation,
                Quaternion.Inverse(aRotation) * bRotation), 0.02f);
            Assert.Less(Mathf.Abs(Vector3.Distance(aPivot, bPivot) - Vector3.Distance(
                a.transform.TransformPoint(a.localPivotPosition), b.transform.TransformPoint(b.localPivotPosition))), 0.0003f);
            VirtualPivotSession.FinishDrag();
            Assert.IsTrue(VirtualPivotProjectSettings.TrySetRotationMode(MultipleRotationMode.IndividualPivots));
            Tools.pivotMode = PivotMode.Center;
            VirtualPivotSession.BeginDrag();
            Near(VirtualPivotSession.Drag.HandlePosition, a.transform.TransformPoint(a.localPivotPosition));
        }

        [TestCase(PivotMode.Pivot)]
        [TestCase(PivotMode.Center)]
        public void RotationSettingDoesNotChangeMoveHandleOrMovement(PivotMode pivotMode)
        {
            var a = Make("A", Vector3.left * 4, Vector3.up);
            var b = Make("B", Vector3.right * 6, Vector3.forward);
            Selection.objects = new Object[] { a.gameObject, b.gameObject };
            Tools.pivotMode = pivotMode;
            var selected = new[] { a, b };
            var moveHandle = VirtualPivotSelection.HandlePosition(a, selected);
            var beforeA = a.transform.position; var beforeB = b.transform.position;
            var delta = new Vector3(1, 2, -3);
            foreach (var mode in new[] { MultipleRotationMode.Group, MultipleRotationMode.IndividualPivots })
            {
                a.transform.position = beforeA; b.transform.position = beforeB;
                VirtualPivotProjectSettings.TrySetRotationMode(mode);
                var drag = new VirtualPivotDrag(a, selected, VirtualPivotSelection.TopLevelTargets());
                Near(drag.MoveHandlePosition, moveHandle);
                drag.MoveTo(moveHandle + delta);
                Near(a.transform.position, beforeA + delta); Near(b.transform.position, beforeB + delta);
            }
        }

        [TestCase(PivotMode.Pivot)]
        [TestCase(PivotMode.Center)]
        public void SingleSelectionStillRotatesAboutSavedPivotInEitherProjectMode(PivotMode pivotMode)
        {
            var a = Make("A", Vector3.left * 4, Vector3.up);
            Selection.activeGameObject = a.gameObject; Tools.pivotMode = pivotMode;
            var originalPosition = a.transform.position; var originalRotation = a.transform.localRotation;
            var pivot = a.transform.TransformPoint(a.localPivotPosition);
            Quaternion result = Quaternion.identity;
            foreach (var mode in new[] { MultipleRotationMode.Group, MultipleRotationMode.IndividualPivots })
            {
                a.transform.position = originalPosition; a.transform.localRotation = originalRotation;
                VirtualPivotProjectSettings.TrySetRotationMode(mode);
                var drag = new VirtualPivotDrag(a, new[] { a }, new[] { a });
                Near(drag.HandlePosition, pivot);
                drag.RotateTo(drag.HandleRotation * Quaternion.AngleAxis(38, Vector3.forward));
                Near(a.transform.TransformPoint(a.localPivotPosition), pivot);
                if (mode == MultipleRotationMode.Group) result = a.transform.rotation;
                else Assert.Less(Quaternion.Angle(result, a.transform.rotation), 0.02f);
            }
        }

        // Invoked separately by Unity CLI so persistence is checked across real Editor processes.
        public static void WriteSettingForReloadCheck()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Validation only");
            if (!File.Exists(VirtualPivotProjectSettings.SettingsFile) && VirtualPivotProjectSettings.RotationMode != MultipleRotationMode.Group)
                throw new Exception("A project with no settings must default to grouped rotation");
            if (!VirtualPivotProjectSettings.TrySetRotationMode(MultipleRotationMode.IndividualPivots))
                throw new Exception("Could not save the project setting");
            Directory.CreateDirectory("Library");
            File.WriteAllText("Library/VirtualPivotSettingsWrite.txt", "IndividualPivots saved");
        }

        public static void VerifySettingAfterReload()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Validation only");
            if (VirtualPivotProjectSettings.RotationMode != MultipleRotationMode.IndividualPivots)
                throw new Exception("Project setting did not survive an Editor restart");
            if (VirtualPivotSession.Mode != VirtualPivotMode.None)
                throw new Exception("Manipulation mode must not be restored on restart");
            Directory.CreateDirectory("Library");
            File.WriteAllText("Library/VirtualPivotSettingsReload.txt", "Persisted setting reloaded; manipulation mode is off");
            VirtualPivotProjectSettings.TrySetRotationMode(MultipleRotationMode.Group);
        }
    }
}
