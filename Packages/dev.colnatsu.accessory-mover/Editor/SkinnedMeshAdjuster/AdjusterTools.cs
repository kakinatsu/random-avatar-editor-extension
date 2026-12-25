using System;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Editor
{
    [EditorToolContext("衣装の小物だけ動かすくん")]
    public sealed class AdjusterToolContext : EditorToolContext
    {
        private GameObjectToolContext standard;
        protected override Type GetEditorToolType(Tool tool)
        {
            switch (tool)
            {
                case Tool.Move: return typeof(AdjusterMoveTool);
                case Tool.Rotate: return typeof(AdjusterRotateTool);
                case Tool.Scale: return typeof(AdjusterScaleTool);
                default:
                    if (!standard) { standard = CreateInstance<GameObjectToolContext>(); standard.hideFlags = HideFlags.HideAndDontSave; }
                    return standard.ResolveTool(tool);
            }
        }
        private void OnDisable() { if (standard) DestroyImmediate(standard); }
    }

    internal abstract class AdjusterTool : EditorTool
    {
        public override void OnWillBeDeactivated() => AdjusterSession.FinishDrag();
        public override void OnToolGUI(EditorWindow window)
        {
            var target = AdjusterSession.Target;
            if (!(window is SceneView) || !target || !target.enabled || !target.referenceBone) return;
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape && AdjusterSession.Dragging)
            { AdjusterSession.CancelDrag(); Event.current.Use(); return; }
            var before = GUIUtility.hotControl;
            Draw(target);
            if (before == 0 && GUIUtility.hotControl != 0) AdjusterSession.BeginDrag();
            if (AdjusterSession.Dragging && (Event.current.rawType == EventType.MouseUp || GUIUtility.hotControl == 0)) AdjusterSession.FinishDrag();
        }
        protected static Vector3 Pivot(Settings s) => AdjusterPreviewState.Frame(s).MultiplyPoint3x4(s.boneLocalPivot + s.adjustment.position);
        protected static Quaternion Orientation(Settings s) => Tools.pivotRotation == PivotRotation.Global ? Quaternion.identity :
            AdjusterPreviewState.Rotation(s) * Quaternion.Euler(s.adjustment.rotation);
        protected abstract void Draw(Settings settings);
    }

    [EditorTool("小物を移動")]
    internal sealed class AdjusterMoveTool : AdjusterTool
    {
        protected override void Draw(Settings s)
        {
            var pivot = Pivot(s);
            EditorGUI.BeginChangeCheck();
            var desired = Handles.PositionHandle(pivot, Orientation(s));
            if (!EditorGUI.EndChangeCheck()) return;
            AdjusterSession.BeginDrag();
            AdjusterSession.ApplyWorldOperation(Matrix4x4.Translate(desired - AdjusterSession.DragPivotWorld));
        }
    }

    [EditorTool("小物を回転")]
    internal sealed class AdjusterRotateTool : AdjusterTool
    {
        private Quaternion handleRotation, startRotation;
        protected override void Draw(Settings s)
        {
            if (!AdjusterSession.Dragging) handleRotation = startRotation = Orientation(s);
            EditorGUI.BeginChangeCheck();
            var desired = Handles.RotationHandle(handleRotation, Pivot(s));
            if (!EditorGUI.EndChangeCheck()) return;
            AdjusterSession.BeginDrag();
            handleRotation = desired;
            var pivot = AdjusterSession.DragPivotWorld;
            AdjusterSession.ApplyWorldOperation(Matrix4x4.Translate(pivot) * Matrix4x4.Rotate(desired * Quaternion.Inverse(startRotation)) * Matrix4x4.Translate(-pivot));
        }
    }

    [EditorTool("小物を拡大縮小")]
    internal sealed class AdjusterScaleTool : AdjusterTool
    {
        protected override void Draw(Settings s)
        {
            var pivot = Pivot(s);
            var orientation = AdjusterPreviewState.Rotation(s) * Quaternion.Euler(s.adjustment.rotation);
            EditorGUI.BeginChangeCheck();
            var scale = Handles.ScaleHandle(s.adjustment.scale, pivot, orientation, HandleUtility.GetHandleSize(pivot));
            if (!EditorGUI.EndChangeCheck()) return;
            if (s.uniformScale)
            {
                var change = scale - s.adjustment.scale;
                var axis = Mathf.Abs(change.x) >= Mathf.Abs(change.y) && Mathf.Abs(change.x) >= Mathf.Abs(change.z) ? 0 : Mathf.Abs(change.y) >= Mathf.Abs(change.z) ? 1 : 2;
                scale = Vector3.one * scale[axis];
            }
            AdjusterSession.BeginDrag();
            var old = AdjusterSession.DragStart.scale;
            var ratio = new Vector3(scale.x / old.x, scale.y / old.y, scale.z / old.z);
            var rotation = Matrix4x4.Rotate(orientation);
            AdjusterSession.ApplyWorldOperation(Matrix4x4.Translate(pivot) * rotation * Matrix4x4.Scale(ratio) * rotation.inverse * Matrix4x4.Translate(-pivot));
        }
    }
}
