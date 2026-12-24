using System;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Kakinatsu.VirtualPivot.Editor
{
    [EditorToolContext("Virtual Pivot")]
    public sealed class VirtualPivotToolContext : EditorToolContext
    {
        private GameObjectToolContext standard;

        private void OnDisable()
        {
            if (standard) UnityEngine.Object.DestroyImmediate(standard);
        }

        protected override Type GetEditorToolType(Tool tool)
        {
            switch (tool)
            {
                case Tool.Move: return typeof(MoveVirtualPivotTool);
                case Tool.Rotate: return typeof(RotateVirtualPivotTool);
                // Preserve native tools, including Scale. Session exits when one is selected.
                default:
                    if (!standard)
                    {
                        standard = CreateInstance<GameObjectToolContext>();
                        standard.hideFlags = HideFlags.HideAndDontSave;
                    }
                    return standard.ResolveTool(tool);
            }
        }
    }

    internal abstract class VirtualPivotTool : EditorTool
    {
        public override void OnWillBeDeactivated() { VirtualPivotSession.FinishDrag(); }

        protected static bool GetTarget(EditorWindow window, VirtualPivotMode expected, out VirtualPivot pivot)
        {
            pivot = VirtualPivotSession.Target;
            return window is SceneView && VirtualPivotSession.Mode == expected && pivot && pivot.enabled &&
                VirtualPivotSession.MatchesSelection();
        }

        protected static Quaternion Orientation(Transform transform)
        {
            return Tools.pivotRotation == PivotRotation.Local ? transform.rotation : Quaternion.identity;
        }

        protected static void CaptureControl(int before)
        {
            if (before == 0 && GUIUtility.hotControl != 0) VirtualPivotSession.BeginDrag();
        }

        protected static void EndGUI()
        {
            if (VirtualPivotSession.IsDragging &&
                (Event.current.rawType == EventType.MouseUp || GUIUtility.hotControl == 0))
                VirtualPivotSession.FinishDrag();
        }
    }

    internal sealed class EditVirtualPivotTool : VirtualPivotTool
    {
        public override void OnToolGUI(EditorWindow window)
        {
            if (!GetTarget(window, VirtualPivotMode.Edit, out var pivot)) return;
            int before = GUIUtility.hotControl;
            EditorGUI.BeginChangeCheck();
            var world = Handles.PositionHandle(pivot.transform.TransformPoint(pivot.localPivotPosition), Orientation(pivot.transform));
            bool changed = EditorGUI.EndChangeCheck();
            CaptureControl(before);
            if (changed)
            {
                VirtualPivotSession.RecordChange();
                VirtualPivotOperations.SetPivotWorldPosition(pivot, world);
                VirtualPivotOperations.SaveChange(pivot);
            }
            EndGUI();
        }
    }

    internal sealed class MoveVirtualPivotTool : VirtualPivotTool
    {
        public override void OnToolGUI(EditorWindow window)
        {
            if (!GetTarget(window, VirtualPivotMode.Use, out var pivot)) return;
            int before = GUIUtility.hotControl;
            EditorGUI.BeginChangeCheck();
            var world = Handles.PositionHandle(
                VirtualPivotSelection.HandlePosition(pivot, VirtualPivotSession.SelectedTargets), Orientation(pivot.transform));
            bool changed = EditorGUI.EndChangeCheck();
            CaptureControl(before);
            if (changed)
            {
                VirtualPivotSession.RecordChange();
                VirtualPivotSession.Drag.MoveTo(world);
            }
            EndGUI();
        }
    }

    internal sealed class RotateVirtualPivotTool : VirtualPivotTool
    {
        private Quaternion handleRotation;

        public override void OnToolGUI(EditorWindow window)
        {
            if (!GetTarget(window, VirtualPivotMode.Use, out var pivot)) return;
            if (!VirtualPivotSession.IsDragging) handleRotation = Orientation(pivot.transform);
            int before = GUIUtility.hotControl;
            EditorGUI.BeginChangeCheck();
            var rotation = Handles.RotationHandle(handleRotation,
                VirtualPivotSession.IsDragging ? VirtualPivotSession.DragWorldPivot
                    : VirtualPivotSelection.RotationHandlePosition(pivot, VirtualPivotSession.SelectedTargets, VirtualPivotProjectSettings.RotationMode));
            bool changed = EditorGUI.EndChangeCheck();
            CaptureControl(before);
            if (changed)
            {
                VirtualPivotSession.RecordChange();
                handleRotation = rotation;
                VirtualPivotSession.Drag.RotateTo(rotation);
            }
            EndGUI();
        }
    }
}
