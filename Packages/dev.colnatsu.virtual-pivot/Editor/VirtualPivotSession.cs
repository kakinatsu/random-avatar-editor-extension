using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Kakinatsu.VirtualPivot.Editor
{
    internal enum VirtualPivotMode { None, Edit, Use }

    [InitializeOnLoad]
    internal static class VirtualPivotSession
    {
        internal static event System.Action StateChanged;
        internal static VirtualPivot Target { get; private set; }
        internal static VirtualPivot[] SelectedTargets { get; private set; } = System.Array.Empty<VirtualPivot>();
        internal static VirtualPivot[] OperatedTargets { get; private set; } = System.Array.Empty<VirtualPivot>();
        internal static VirtualPivotDrag Drag { get; private set; }
        internal static VirtualPivotMode Mode { get; private set; }
        internal static bool IsDragging { get; private set; }
        internal static Vector3 DragWorldPivot { get; private set; }
        private static int undoGroup;
        private static int dragControl;
        private static Tool previousTool = Tool.Move;
        private static bool changing;

        static VirtualPivotSession()
        {
            Selection.selectionChanged += CheckState;
            EditorApplication.update += CheckState;
            ToolManager.activeToolChanged += ScheduleCheck;
            ToolManager.activeContextChanged += ScheduleCheck;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosing += OnSceneClosing;
            AssemblyReloadEvents.beforeAssemblyReload += Exit;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Undo.undoRedoPerformed += OnUndoRedo;
            Tools.pivotModeChanged += OnHandleSettingsChanged;
            Tools.pivotRotationChanged += OnHandleSettingsChanged;
        }

        internal static bool Activate(VirtualPivot pivot, VirtualPivotMode mode)
        {
            if (!pivot || mode == VirtualPivotMode.None ||
                !VirtualPivotSelection.TryGet(out var selected, out var active, out _) || active != pivot ||
                (mode == VirtualPivotMode.Edit && selected.Length != 1)) return false;
            Exit();
            previousTool = Tools.current == Tool.Custom || Tools.current == Tool.None ? Tool.Move : Tools.current;
            changing = true;
            try
            {
                Target = active;
                SelectedTargets = selected;
                OperatedTargets = VirtualPivotSelection.TopLevelTargets();
                Mode = mode;
                if (mode == VirtualPivotMode.Edit)
                {
                    ToolManager.SetActiveContext<GameObjectToolContext>();
                    ToolManager.SetActiveTool<EditVirtualPivotTool>();
                }
                else
                {
                    Tools.current = Tool.Move;
                    ToolManager.SetActiveContext<VirtualPivotToolContext>();
                    Tools.current = Tool.Move;
                }
            }
            finally { changing = false; }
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
                bool editTool = ToolManager.activeToolType == typeof(EditVirtualPivotTool);
                Target = null;
                SelectedTargets = System.Array.Empty<VirtualPivot>();
                OperatedTargets = System.Array.Empty<VirtualPivot>();
                Mode = VirtualPivotMode.None;
                if (ToolManager.activeContextType == typeof(VirtualPivotToolContext))
                    ToolManager.SetActiveContext<GameObjectToolContext>();
                if (editTool || ToolManager.activeToolType == typeof(MoveVirtualPivotTool) ||
                    ToolManager.activeToolType == typeof(RotateVirtualPivotTool))
                    Tools.current = previousTool;
            }
            finally { changing = false; }
            StateChanged?.Invoke();
            SceneView.RepaintAll();
        }

        private static void ScheduleCheck() { EditorApplication.delayCall += CheckState; }
        private static void OnSceneOpened(Scene scene, OpenSceneMode mode) { Exit(); }
        private static void OnSceneClosing(Scene scene, bool removingScene) { Exit(); }
        private static void OnPlayModeChanged(PlayModeStateChange state) { Exit(); }
        private static void OnHandleSettingsChanged() { FinishDrag(); SceneView.RepaintAll(); }
        private static void OnUndoRedo() { FinishDrag(); CheckState(); SceneView.RepaintAll(); }

        internal static void CheckState()
        {
            if (changing) return;
            if (Mode == VirtualPivotMode.None)
            {
                if (ToolManager.activeContextType == typeof(VirtualPivotToolContext) ||
                    ToolManager.activeToolType == typeof(EditVirtualPivotTool)) Exit();
                return;
            }
            bool valid = MatchesSelection();
            if (!valid || (Mode == VirtualPivotMode.Edit && ToolManager.activeToolType != typeof(EditVirtualPivotTool)) ||
                (Mode == VirtualPivotMode.Use && (ToolManager.activeContextType != typeof(VirtualPivotToolContext) ||
                    (ToolManager.activeToolType != typeof(MoveVirtualPivotTool) &&
                     ToolManager.activeToolType != typeof(RotateVirtualPivotTool))))) Exit();
        }

        internal static bool MatchesSelection()
        {
            if (!Target || !VirtualPivotSelection.TryGet(out var selected, out var active, out _) ||
                active != Target || selected.Length != SelectedTargets.Length ||
                (Mode == VirtualPivotMode.Edit && selected.Length != 1)) return false;
            foreach (var pivot in selected)
                if (System.Array.IndexOf(SelectedTargets, pivot) < 0) return false;
            var operated = VirtualPivotSelection.TopLevelTargets();
            if (operated.Length != OperatedTargets.Length) return false;
            foreach (var pivot in operated)
                if (System.Array.IndexOf(OperatedTargets, pivot) < 0) return false;
            return true;
        }

        internal static void BeginDrag()
        {
            if (IsDragging || !Target) return;
            Undo.IncrementCurrentGroup();
            undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(Mode == VirtualPivotMode.Edit ? "Edit Virtual Pivot" : "Transform Around Virtual Pivot");
            Drag = new VirtualPivotDrag(Target, SelectedTargets, OperatedTargets);
            DragWorldPivot = Drag.HandlePosition;
            dragControl = GUIUtility.hotControl;
            IsDragging = true;
        }

        internal static void RecordChange()
        {
            BeginDrag();
            if (Mode == VirtualPivotMode.Edit) Undo.RecordObject(Target, "Edit Virtual Pivot");
            else Undo.RecordObjects(Drag.UndoTargets, "Transform Around Virtual Pivots");
        }

        internal static void FinishDrag()
        {
            if (!IsDragging) return;
            Undo.FlushUndoRecordObjects();
            Undo.CollapseUndoOperations(undoGroup);
            IsDragging = false;
            Drag = null;
            if (dragControl != 0 && GUIUtility.hotControl == dragControl) GUIUtility.hotControl = 0;
            dragControl = 0;
        }
    }
}
