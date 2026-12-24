using System;
using System.Collections.Generic;
using Kakinatsu.VirtualPivot.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEditorInternal;
using Object = UnityEngine.Object;

namespace Kakinatsu.VirtualPivot.Tests
{
    public class VirtualPivotMultiSelectionTests
    {
        private MultipleRotationMode previousRotationMode;
        [SetUp]
        public void SetUp()
        {
            VirtualPivotSession.Exit();
            previousRotationMode = VirtualPivotProjectSettings.RotationMode;
            VirtualPivotProjectSettings.TrySetRotationMode(MultipleRotationMode.Group);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Tools.current = Tool.Move;
            Undo.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            VirtualPivotSession.Exit();
            VirtualPivotProjectSettings.TrySetRotationMode(previousRotationMode);
            Selection.objects = Array.Empty<Object>();
            Undo.ClearAll();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        private static VirtualPivot Make(string name, Vector3 position, Vector3 localPivot, bool geometry = true)
        {
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(17, position.x * 9, 12));
            var pivot = go.AddComponent<VirtualPivot>();
            pivot.localPivotPosition = localPivot;
            if (geometry)
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = "Geometry";
                cube.transform.SetParent(go.transform, false);
                cube.transform.localPosition = new Vector3(1, 0.7f, -0.3f);
            }
            return pivot;
        }

        private static void Select(VirtualPivot active, params VirtualPivot[] selected)
        {
            var objects = new List<Object> { active.gameObject };
            foreach (var pivot in selected)
                if (pivot != active) objects.Add(pivot.gameObject);
            Selection.objects = objects.ToArray();
            Assert.AreEqual(selected.Length, Selection.gameObjects.Length, "Reference setup must preserve the multi-selection.");
            Assert.AreSame(active.gameObject, Selection.activeGameObject);
        }

        private static void Recenter(VirtualPivot pivot)
        {
            var local = pivot.localPivotPosition;
            var world = pivot.transform.TransformPoint(local);
            foreach (Transform child in pivot.transform) child.localPosition -= local;
            pivot.transform.position = world;
            pivot.localPivotPosition = Vector3.zero;
        }

        private static VirtualPivot Reference(VirtualPivot source)
        {
            var reference = Object.Instantiate(source, source.transform.parent);
            reference.name = source.name + " reference";
            Recenter(reference);
            return reference;
        }

        private static void Near(Vector3 actual, Vector3 expected)
        {
            Assert.Less(Vector3.Distance(actual, expected), 0.0005f, actual + " != " + expected);
        }

        private static void SamePose(VirtualPivot actual, VirtualPivot reference)
        {
            Near(actual.transform.TransformPoint(actual.localPivotPosition), reference.transform.position);
            Assert.Less(Quaternion.Angle(actual.transform.rotation, reference.transform.rotation), 0.02f);
            var actualGeometry = actual.transform.Find("Geometry");
            if (actualGeometry)
            {
                var expectedGeometry = reference.transform.Find("Geometry");
                for (int i = 0; i < 4; i++)
                    Assert.Less(Vector4.Distance(actualGeometry.localToWorldMatrix.GetColumn(i),
                        expectedGeometry.localToWorldMatrix.GetColumn(i)), 0.001f);
            }
        }

        [TestCase(true, PivotMode.Pivot, PivotRotation.Global, true, false)]
        [TestCase(true, PivotMode.Pivot, PivotRotation.Local, true, false)]
        [TestCase(true, PivotMode.Center, PivotRotation.Global, true, false)]
        [TestCase(true, PivotMode.Center, PivotRotation.Local, true, false)]
        [TestCase(false, PivotMode.Pivot, PivotRotation.Global, true, false)]
        [TestCase(false, PivotMode.Pivot, PivotRotation.Local, true, false)]
        [TestCase(false, PivotMode.Center, PivotRotation.Global, true, false)]
        [TestCase(false, PivotMode.Center, PivotRotation.Local, true, false)]
        [TestCase(true, PivotMode.Pivot, PivotRotation.Global, true, true)]
        [TestCase(true, PivotMode.Pivot, PivotRotation.Local, true, true)]
        [TestCase(true, PivotMode.Center, PivotRotation.Global, true, true)]
        [TestCase(true, PivotMode.Center, PivotRotation.Local, true, true)]
        [TestCase(false, PivotMode.Pivot, PivotRotation.Global, true, true)]
        [TestCase(false, PivotMode.Pivot, PivotRotation.Local, true, true)]
        [TestCase(false, PivotMode.Center, PivotRotation.Global, true, true)]
        [TestCase(false, PivotMode.Center, PivotRotation.Local, true, true)]
        [TestCase(true, PivotMode.Pivot, PivotRotation.Global, false, false)]
        [TestCase(true, PivotMode.Pivot, PivotRotation.Local, false, false)]
        [TestCase(true, PivotMode.Center, PivotRotation.Global, false, false)]
        [TestCase(true, PivotMode.Center, PivotRotation.Local, false, false)]
        [TestCase(false, PivotMode.Pivot, PivotRotation.Global, false, false)]
        [TestCase(false, PivotMode.Pivot, PivotRotation.Local, false, false)]
        [TestCase(false, PivotMode.Center, PivotRotation.Global, false, false)]
        [TestCase(false, PivotMode.Center, PivotRotation.Local, false, false)]
        public void RotationMatchesNativeTransformsWithRealRecenteredOrigins(
            bool group, PivotMode mode, PivotRotation axes, bool geometry, bool scaledParent)
        {
            VirtualPivotProjectSettings.TrySetRotationMode(group ? MultipleRotationMode.Group : MultipleRotationMode.IndividualPivots);
            var a = Make("A", new Vector3(-3, 2, 1), new Vector3(2, 0, -1), geometry);
            var b = Make("B", new Vector3(6, -1, 2), new Vector3(-1, 2, 0.5f), geometry);
            var c = Make("C", new Vector3(17, 4, -2), new Vector3(0, 0, 3), geometry);
            if (scaledParent)
            {
                var parent = new GameObject("Scaled parent");
                parent.transform.SetPositionAndRotation(new Vector3(3, 1, 2), Quaternion.Euler(25, 35, 15));
                parent.transform.localScale = new Vector3(2, 0.5f, -1.5f);
                foreach (var p in new[] { a, b, c }) p.transform.SetParent(parent.transform, false);
            }
            var originals = new[] { a, b, c };
            var positions = new Vector3[originals.Length];
            var rotations = new Quaternion[originals.Length];
            for (int i = 0; i < originals.Length; i++)
            {
                positions[i] = originals[i].transform.position;
                rotations[i] = originals[i].transform.rotation;
            }
            var references = new[] { Reference(a), Reference(b), Reference(c) };
            for (int i = 0; i < originals.Length; i++) SamePose(originals[i], references[i]);
            Physics.SyncTransforms();
            Tools.pivotMode = mode;
            Tools.pivotRotation = axes;
            Select(b, originals);
            var localPivots = new[] { a.localPivotPosition, b.localPivotPosition, c.localPivotPosition };
            var drag = new VirtualPivotDrag(b, originals, VirtualPivotSelection.TopLevelTargets());
            Select(references[1], references);
            var standardCenter = group ? InternalEditorUtility.CalculateSelectionBounds(true, false).center
                : references[1].transform.position;
            Near(drag.HandlePosition, standardCenter);
            var frame = axes == PivotRotation.Local ? references[1].transform.rotation : Quaternion.identity;
            var axis = new Vector3(1, 2, -1).normalized;
            const float angle = 67;
            foreach (var reference in references)
            {
                // Same native Transform operations and branches used by Unity 2022.3 RotateTool.
                if (group)
                    reference.transform.RotateAround(standardCenter, frame * axis, angle);
                else if (axes == PivotRotation.Local)
                    reference.transform.Rotate(reference.transform.rotation * axis, angle, Space.World);
                else reference.transform.Rotate(frame * axis, angle, Space.World);
            }
            drag.RotateTo(drag.HandleRotation * Quaternion.AngleAxis(angle, axis));
            for (int i = 0; i < originals.Length; i++)
            {
                SamePose(originals[i], references[i]);
                Assert.AreEqual(localPivots[i], originals[i].localPivotPosition);
            }
            drag.RotateTo(drag.HandleRotation * Quaternion.AngleAxis(360, axis));
            for (int i = 0; i < originals.Length; i++)
            {
                Near(originals[i].transform.position, positions[i]);
                Assert.Less(Quaternion.Angle(originals[i].transform.rotation, rotations[i]), 0.02f);
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void CenterMatchesNativeWithRendererlessOrInactiveObjects(int inactive)
        {
            var a = Make("A", new Vector3(-10, 0, 0), new Vector3(3, 1, 0));
            var b = Make("B", new Vector3(100, 2, 0), new Vector3(-9, 5, 0), false);
            if (inactive == 1) a.transform.Find("Geometry").gameObject.SetActive(false);
            if (inactive == 2) a.gameObject.SetActive(false);
            var references = new[] { Reference(a), Reference(b) };
            Tools.pivotMode = PivotMode.Center;
            Select(a, a, b);
            var actual = VirtualPivotSelection.HandlePosition(a, new[] { a, b });
            Select(references[0], references);
            Near(actual, InternalEditorUtility.CalculateSelectionBounds(true, false).center);
        }

        [Test]
        public void MoveAndUndoAffectAllTargetsAsOneDrag()
        {
            var a = Make("A", Vector3.left * 2, Vector3.right);
            var b = Make("B", Vector3.right * 4, Vector3.up);
            Select(a, a, b);
            Assert.IsTrue(VirtualPivotSession.Activate(a, VirtualPivotMode.Use));
            var aBefore = a.transform.position;
            var bBefore = b.transform.position;
            var center = VirtualPivotSelection.HandlePosition(a, VirtualPivotSession.SelectedTargets);
            var delta = new Vector3(1, -2, 3);
            for (int i = 1; i <= 3; i++)
            {
                VirtualPivotSession.RecordChange();
                VirtualPivotSession.Drag.MoveTo(center + delta * i);
                Undo.FlushUndoRecordObjects();
            }
            VirtualPivotSession.FinishDrag();
            Near(a.transform.position, aBefore + delta * 3);
            Near(b.transform.position, bBefore + delta * 3);
            Undo.PerformUndo();
            Near(a.transform.position, aBefore);
            Near(b.transform.position, bBefore);
            Undo.PerformRedo();
            Near(a.transform.position, aBefore + delta * 3);
            Near(b.transform.position, bBefore + delta * 3);
            Assert.AreEqual(Vector3.right, a.localPivotPosition);
            Assert.AreEqual(Vector3.up, b.localPivotPosition);
        }

        [TestCase(PivotMode.Pivot, PivotRotation.Local)]
        [TestCase(PivotMode.Center, PivotRotation.Global)]
        public void SelectedChildFollowsItsParentExactlyOnce(PivotMode mode, PivotRotation axes)
        {
            VirtualPivotProjectSettings.TrySetRotationMode(mode == PivotMode.Center ? MultipleRotationMode.Group : MultipleRotationMode.IndividualPivots);
            var parent = Make("Parent", Vector3.right * 3, Vector3.up);
            var child = Make("Child", Vector3.right * 5, Vector3.forward);
            child.transform.SetParent(parent.transform, true);
            var referenceParent = Reference(parent);
            var referenceChild = referenceParent.transform.Find("Child").GetComponent<VirtualPivot>();
            Recenter(referenceChild);
            Tools.pivotMode = mode;
            Tools.pivotRotation = axes;
            Select(child, parent, child);
            var operated = VirtualPivotSelection.TopLevelTargets();
            Assert.AreEqual(1, operated.Length);
            Assert.AreSame(parent, operated[0]);
            var drag = new VirtualPivotDrag(child, new[] { parent, child }, operated);
            Select(referenceChild, referenceParent, referenceChild);
            var frame = axes == PivotRotation.Local ? referenceChild.transform.rotation : Quaternion.identity;
            var center = mode == PivotMode.Center ? InternalEditorUtility.CalculateSelectionBounds(true, false).center
                : referenceChild.transform.position;
            Near(drag.HandlePosition, center);
            if (mode == PivotMode.Center) referenceParent.transform.RotateAround(center, frame * Vector3.up, 45);
            else referenceParent.transform.Rotate(referenceParent.transform.rotation * Vector3.up, 45, Space.World);
            drag.RotateTo(drag.HandleRotation * Quaternion.AngleAxis(45, Vector3.up));
            SamePose(parent, referenceParent);
            Near(child.transform.TransformPoint(child.localPivotPosition), referenceChild.transform.position);
            drag = new VirtualPivotDrag(child, new[] { parent, child }, operated);
            var parentBefore = parent.transform.position;
            var childBefore = child.transform.position;
            drag.MoveTo(drag.MoveHandlePosition + Vector3.one);
            Near(parent.transform.position, parentBefore + Vector3.one);
            Near(child.transform.position, childBefore + Vector3.one);
        }

        [Test]
        public void BatchMenuSkipsExistingAndNoOpPreservesModeSelectionAndUndo()
        {
            var a = Make("A", Vector3.zero, new Vector3(2, 3, 4));
            var b = Make("B", Vector3.one, Vector3.zero);
            var c = Make("C", Vector3.right * 5, Vector3.zero);
            Object.DestroyImmediate(b);Object.DestroyImmediate(c);
            var bGo = GameObject.Find("B");var cGo = GameObject.Find("C");
            Selection.activeGameObject = a.gameObject;
            Selection.objects = new Object[] { a.gameObject, bGo, cGo };
            Assert.IsTrue(EditorApplication.ExecuteMenuItem("GameObject/kakinatsu/Virtual Pivot/仮想Pivotを追加"));
            b = bGo.GetComponent<VirtualPivot>();c = cGo.GetComponent<VirtualPivot>();
            Assert.IsNotNull(b);Assert.IsNotNull(c);
            Assert.AreEqual(new Vector3(2, 3, 4), a.localPivotPosition);
            Undo.FlushUndoRecordObjects();Undo.PerformUndo();
            Assert.IsNotNull(a);Assert.IsNull(bGo.GetComponent<VirtualPivot>());Assert.IsNull(cGo.GetComponent<VirtualPivot>());
            Undo.PerformRedo();b = bGo.GetComponent<VirtualPivot>();c = cGo.GetComponent<VirtualPivot>();
            Select(a, a, b, c);
            Assert.IsTrue(VirtualPivotSession.Activate(a, VirtualPivotMode.Use));
            var selection = Selection.objects;
            int group = Undo.GetCurrentGroup();
            Assert.IsTrue(EditorApplication.ExecuteMenuItem("GameObject/kakinatsu/Virtual Pivot/仮想Pivotを追加"));
            CollectionAssert.AreEquivalent(selection, Selection.objects);
            Assert.AreSame(a.gameObject, Selection.activeGameObject);
            Assert.AreEqual(group, Undo.GetCurrentGroup());
            Assert.AreEqual(VirtualPivotMode.Use, VirtualPivotSession.Mode);
            Assert.AreEqual(new Vector3(2, 3, 4), a.localPivotPosition);
        }

        [Test]
        public void BatchAdditionIncludesSelectedChildrenAndSkipsInvalidObjects()
        {
            var parent = Make("Parent", Vector3.zero, Vector3.zero);
            var child = Make("Child", Vector3.right, Vector3.zero);
            child.transform.SetParent(parent.transform, true);
            var unselected = new GameObject("Unselected descendant");
            unselected.transform.SetParent(child.transform, false);
            var invalid = new GameObject("Zero scale"); invalid.transform.localScale = Vector3.zero;
            var parentGo = parent.gameObject; var childGo = child.gameObject;
            Object.DestroyImmediate(parent); Object.DestroyImmediate(child);
            var added = VirtualPivotOperations.AddMany(new[] { parentGo, childGo, invalid }, out var skipped);
            Assert.AreEqual(2, added.Length);
            Assert.AreEqual(1, skipped.Length);
            Assert.IsNotNull(parentGo.GetComponent<VirtualPivot>());
            Assert.IsNotNull(childGo.GetComponent<VirtualPivot>());
            Assert.IsNull(unselected.GetComponent<VirtualPivot>());
            Assert.IsNull(invalid.GetComponent<VirtualPivot>());
            Undo.FlushUndoRecordObjects(); Undo.PerformUndo();
            Assert.IsNull(parentGo.GetComponent<VirtualPivot>());
            Assert.IsNull(childGo.GetComponent<VirtualPivot>());
            Assert.AreSame(parentGo.transform, childGo.transform.parent);
            Undo.PerformRedo();
            Assert.IsNotNull(parentGo.GetComponent<VirtualPivot>());
            Assert.IsNotNull(childGo.GetComponent<VirtualPivot>());
        }

        [Test]
        public void GroupRotationIsOneUndoAndRedoRestoresEveryTarget()
        {
            var a = Make("A", Vector3.left * 4, Vector3.up);
            var b = Make("B", Vector3.right * 6, Vector3.forward);
            Select(a, a, b);
            Tools.pivotMode = PivotMode.Center; Tools.pivotRotation = PivotRotation.Global;
            var aBefore = a.transform.position; var bBefore = b.transform.position;
            var arBefore = a.transform.rotation; var brBefore = b.transform.rotation;
            Assert.IsTrue(VirtualPivotSession.Activate(a, VirtualPivotMode.Use));
            Quaternion frame = VirtualPivotSelection.HandleRotation(a);
            for (int step = 1; step <= 3; step++)
            {
                VirtualPivotSession.RecordChange();
                VirtualPivotSession.Drag.RotateTo(frame * Quaternion.AngleAxis(step * 25, Vector3.up));
                Undo.FlushUndoRecordObjects();
            }
            VirtualPivotSession.FinishDrag();
            var aAfter = a.transform.position; var bAfter = b.transform.position;
            var arAfter = a.transform.rotation; var brAfter = b.transform.rotation;
            Assert.Greater(Vector3.Distance(aAfter, aBefore), 0.1f);
            Assert.Greater(Vector3.Distance(bAfter, bBefore), 0.1f);
            Undo.PerformUndo();
            Near(a.transform.position, aBefore); Near(b.transform.position, bBefore);
            Assert.Less(Quaternion.Angle(a.transform.rotation, arBefore), 0.02f);
            Assert.Less(Quaternion.Angle(b.transform.rotation, brBefore), 0.02f);
            Undo.PerformRedo();
            Near(a.transform.position, aAfter); Near(b.transform.position, bAfter);
            Assert.Less(Quaternion.Angle(a.transform.rotation, arAfter), 0.02f);
            Assert.Less(Quaternion.Angle(b.transform.rotation, brAfter), 0.02f);
            Assert.AreEqual(Vector3.up, a.localPivotPosition);
            Assert.AreEqual(Vector3.forward, b.localPivotPosition);
        }

        [Test]
        public void MixedMissingDisabledOrInvalidSelectionsCannotPartiallyActivate()
        {
            var a = Make("A", Vector3.zero, Vector3.up);
            var b = Make("B", Vector3.one, Vector3.right);
            b.enabled = false;Select(a, a, b);
            Assert.IsFalse(VirtualPivotSession.Activate(a, VirtualPivotMode.Use));
            b.enabled = true;Object.DestroyImmediate(b);
            Assert.IsFalse(VirtualPivotSession.Activate(a, VirtualPivotMode.Use));
            var bGo = GameObject.Find("B");b = VirtualPivotOperations.Add(bGo);
            Select(a, a, b);Assert.IsTrue(VirtualPivotSession.Activate(a, VirtualPivotMode.Use));
            b.enabled = false;VirtualPivotSession.CheckState();
            Assert.AreEqual(VirtualPivotMode.None, VirtualPivotSession.Mode);
            b.enabled = true;Select(a, a, b);
            Assert.IsFalse(VirtualPivotSession.Activate(a, VirtualPivotMode.Edit));
            Assert.IsTrue(VirtualPivotSession.Activate(a, VirtualPivotMode.Use));
            Select(b, a, b);VirtualPivotSession.CheckState();
            Assert.AreEqual(VirtualPivotMode.None, VirtualPivotSession.Mode);
            Assert.IsTrue(VirtualPivotSession.Activate(b, VirtualPivotMode.Use));
            Selection.objects = new Object[] { b.gameObject };VirtualPivotSession.CheckState();
            Assert.AreEqual(VirtualPivotMode.None, VirtualPivotSession.Mode);
            b.transform.localScale = Vector3.zero;Select(a, a, b);
            Assert.IsFalse(VirtualPivotSession.Activate(a, VirtualPivotMode.Use));
        }
    }
}
