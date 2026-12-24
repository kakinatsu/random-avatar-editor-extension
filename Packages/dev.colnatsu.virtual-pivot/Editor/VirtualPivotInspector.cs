using UnityEditor;
using UnityEngine;

namespace Kakinatsu.VirtualPivot.Editor
{
    [CustomEditor(typeof(VirtualPivot))]
    [CanEditMultipleObjects]
    internal sealed class VirtualPivotInspector : UnityEditor.Editor
    {
        private static int pendingSettingsTarget;
        private bool settingsExpanded;

        internal static void ShowSettingsAfterAdd(VirtualPivot pivot)
        {
            pendingSettingsTarget = pivot.GetInstanceID();
        }

        private void OnEnable() { VirtualPivotSession.StateChanged += Repaint; }
        private void OnDisable() { VirtualPivotSession.StateChanged -= Repaint; }

        public override void OnInspectorGUI()
        {
            var pivot = (VirtualPivot)target;
            if (pendingSettingsTarget == pivot.GetInstanceID())
            {
                settingsExpanded = true;
                pendingSettingsTarget = 0;
            }

            bool valid = VirtualPivotSelection.TryGet(out var selected, out var active, out var reason);
            if (valid && (selected.Length != targets.Length || System.Array.IndexOf(selected, pivot) < 0))
            {
                valid = false;
                reason = "Inspectorの対象とHierarchyの選択を一致させてください。";
            }
            bool multiple = Selection.gameObjects.Length > 1 || targets.Length > 1;
            serializedObject.Update();
            using (new EditorGUI.DisabledScope(!valid))
            {
                DrawMainButton(active ? active : pivot);
                if (IsActive(pivot, VirtualPivotMode.Use))
                    EditorGUILayout.LabelField("W：移動 ／ E：回転　クリックで通常操作に戻ります", EditorStyles.wordWrappedMiniLabel);

            }

            EditorGUILayout.Space(6);
            VirtualPivotProjectSettings.DrawSettings(true, !multiple);
            EditorGUILayout.Space(10);
            using (new EditorGUI.DisabledScope(!valid))
            {
                bool editing = IsActive(pivot, VirtualPivotMode.Edit);
                settingsExpanded = EditorGUILayout.Foldout(settingsExpanded,
                    editing ? "仮想Pivotの設定（位置調整中）" : "仮想Pivotの設定", true);
                if (settingsExpanded)
                {
                    using (new EditorGUI.DisabledScope(multiple))
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        var background = GUI.backgroundColor;
                        try
                        {
                            if (editing) GUI.backgroundColor = new Color(0.55f, 0.75f, 1f);
                            if (GUILayout.Button(editing ? "Pivot位置の調整を終了" : "Pivot位置を調整"))
                                ToggleMode(pivot, VirtualPivotMode.Edit);
                        }
                        finally { GUI.backgroundColor = background; }

                        if (IsActive(pivot, VirtualPivotMode.Edit))
                            EditorGUILayout.LabelField("中心の位置だけを調整します。オブジェクトは動きません。", EditorStyles.wordWrappedMiniLabel);

                        EditorGUI.BeginChangeCheck();
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("localPivotPosition"),
                            new GUIContent("ローカルPivot位置"));
                        if (EditorGUI.EndChangeCheck())
                        {
                            VirtualPivotSession.FinishDrag();
                            serializedObject.ApplyModifiedProperties();
                            SceneView.RepaintAll();
                        }
                    }
                    if (multiple)
                        EditorGUILayout.HelpBox("Pivot位置の調整は1つずつ選択してください。", MessageType.Info);
                }
            }
            serializedObject.ApplyModifiedProperties();
            if (!valid) EditorGUILayout.HelpBox(reason, MessageType.Info);
        }

        private static void DrawMainButton(VirtualPivot pivot)
        {
            bool active = IsActive(pivot, VirtualPivotMode.Use);
            var style = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold };
            var background = GUI.backgroundColor;
            try
            {
                if (active)
                {
                    GUI.backgroundColor = new Color(1f, 0.35f, 0.35f);
                    style.normal.textColor = style.hover.textColor =
                        style.active.textColor = style.focused.textColor = Color.white;
                }
                if (GUILayout.Button(active ? "仮想Pivotで移動・回転中" : "仮想Pivotで移動・回転",
                    style, GUILayout.Height(34), GUILayout.ExpandWidth(true)))
                    ToggleMode(pivot, VirtualPivotMode.Use);
            }
            finally { GUI.backgroundColor = background; }
        }

        private static bool IsActive(VirtualPivot pivot, VirtualPivotMode mode)
        {
            return VirtualPivotSession.Mode == mode && System.Array.IndexOf(VirtualPivotSession.SelectedTargets, pivot) >= 0;
        }

        private static void ToggleMode(VirtualPivot pivot, VirtualPivotMode mode)
        {
            if (IsActive(pivot, mode)) VirtualPivotSession.Exit();
            else if (VirtualPivotSelection.TryGet(out _, out var active, out _))
                VirtualPivotSession.Activate(active, mode);
        }
    }
}
