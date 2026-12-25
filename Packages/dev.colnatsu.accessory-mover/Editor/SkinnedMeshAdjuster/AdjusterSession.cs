using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEngine;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Editor
{
    [InitializeOnLoad]
    internal static class AdjusterSession
    {
        internal static Settings Target { get; private set; }
        internal static bool Dragging { get; private set; }
        internal static string LastError { get; private set; }
        internal static Adjustment DragStart { get; private set; }
        internal static Matrix4x4 DragBoneWorld { get; private set; }
        internal static Vector3 DragPivotWorld { get; private set; }
        internal static event System.Action StateChanged;
        private static Adjustment editStart;
        private static bool editStartLock, changing;
        private static int dragGroup;
        private static Tool previousTool;

        static AdjusterSession()
        {
            Selection.selectionChanged += Check;
            EditorApplication.update += Check;
            AssemblyReloadEvents.beforeAssemblyReload += Exit;
            EditorApplication.playModeStateChanged += _ => Exit();
            EditorSceneManager.sceneClosing += (_, __) => Exit();
            ToolManager.activeToolChanged += () => EditorApplication.delayCall += Check;
            ToolManager.activeContextChanged += () => EditorApplication.delayCall += Check;
            Undo.undoRedoPerformed += OnUndo;
        }

        internal static bool Start(Settings target)
        {
            if (!target || !target.enabled || Selection.gameObjects.Length != 1 || Selection.activeGameObject != target.gameObject ||
                EditorApplication.isPlayingOrWillChangePlaymode) return false;
            Exit();
            if (!AdjusterOperations.InitializePivot(target, out var reason)) { LastError = reason; return false; }
            Target = target;
            editStart = target.adjustment;
            editStartLock = target.uniformScale;
            previousTool = Tools.current == Tool.Custom || Tools.current == Tool.None ? Tool.Move : Tools.current;
            changing = true;
            try
            {
                Tools.current = Tool.Move;
                ToolManager.SetActiveContext<AdjusterToolContext>();
                Tools.current = Tool.Move;
            }
            finally { changing = false; }
            LastError = null;
            StateChanged?.Invoke();
            SceneView.RepaintAll();
            return true;
        }

        internal static void Exit()
        {
            if (changing) return;
            FinishDrag();
            changing = true;
            try
            {
                var ours = ToolManager.activeContextType == typeof(AdjusterToolContext);
                Target = null;
                if (ours) { ToolManager.SetActiveContext<GameObjectToolContext>(); Tools.current = previousTool; }
            }
            finally { changing = false; }
            StateChanged?.Invoke();
            SceneView.RepaintAll();
        }

        internal static void CancelEdit()
        {
            FinishDrag();
            if (Target)
            {
                Undo.RecordObject(Target, "小物の編集をキャンセル");
                Target.adjustment = editStart;
                Target.uniformScale = editStartLock;
                AdjusterOperations.Changed(Target);
            }
            Exit();
        }

        private static void Check()
        {
            if (changing || !Target) { if (!changing && ToolManager.activeContextType == typeof(AdjusterToolContext)) Exit(); return; }
            if (!Target.enabled || !Target.gameObject.activeInHierarchy || Selection.gameObjects.Length != 1 ||
                Selection.activeGameObject != Target.gameObject || ToolManager.activeContextType != typeof(AdjusterToolContext) ||
                (ToolManager.activeToolType != typeof(AdjusterMoveTool) && ToolManager.activeToolType != typeof(AdjusterRotateTool) && ToolManager.activeToolType != typeof(AdjusterScaleTool))) Exit();
        }

        private static void OnUndo() { FinishDrag(); Check(); StateChanged?.Invoke(); SceneView.RepaintAll(); }

        internal static void BeginDrag()
        {
            if (Dragging || !Target || !Target.referenceBone) return;
            Undo.IncrementCurrentGroup();
            dragGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("小物をギズモで調整");
            DragStart = Target.adjustment;
            DragBoneWorld = AdjusterPreviewState.Frame(Target);
            DragPivotWorld = DragBoneWorld.MultiplyPoint3x4(Target.boneLocalPivot + DragStart.position);
            Dragging = true;
        }

        internal static bool ApplyWorldOperation(Matrix4x4 operation)
        {
            BeginDrag();
            if (!Dragging) return false;
            var desired = DragBoneWorld.inverse * operation * DragBoneWorld * AdjustmentMath.Matrix(DragStart, Target.boneLocalPivot);
            if (!AdjustmentMath.TryAdjustment(desired, Target.boneLocalPivot, out var value))
            { LastError = "この操作を補正のTRSとして正確に保存できません。直前の有効値を維持します。"; StateChanged?.Invoke(); return false; }
            var success = AdjusterOperations.Set(Target, value, out var reason);
            LastError = success ? null : reason;
            StateChanged?.Invoke();
            return success;
        }

        internal static void FinishDrag()
        {
            if (!Dragging) return;
            Undo.FlushUndoRecordObjects();
            Undo.CollapseUndoOperations(dragGroup);
            Dragging = false;
        }

        internal static void CancelDrag()
        {
            if (!Dragging || !Target) return;
            Undo.RecordObject(Target, "小物のドラッグを取り消す");
            Target.adjustment = DragStart;
            AdjusterOperations.Changed(Target);
            FinishDrag();
            GUIUtility.hotControl = 0;
            LastError = null;
            StateChanged?.Invoke();
        }
    }
}
