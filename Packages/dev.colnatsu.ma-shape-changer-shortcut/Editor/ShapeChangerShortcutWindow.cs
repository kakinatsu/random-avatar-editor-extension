using System;
using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;

namespace Kakinatsu.ShapeChangerShortcut.Editor
{
    internal sealed class ShapeChangerShortcutWindow : EditorWindow
    {
        internal const string Menu = "GameObject/アバター改変ツール詰め合わせ/MA Shape Changerを付ける…";
        private const string Title = "MA Shape Changer ショートカット";
        private static readonly string[] Types = { "Delete", "Set" };

        // スクリプトの再コンパイル後も、開いたまま使えるように保存する
        [SerializeField] private GameObject[] targets = Array.Empty<GameObject>();
        [SerializeField] private SkinnedMeshRenderer body;
        private Transform avatar;
        private List<ShapeRow> rows;
        private bool stale;
        private string targetProblem;
        private string bodyProblem;
        private string search = "";
        private Vector2 scroll;

        internal IReadOnlyList<ShapeRow> Rows => rows;
        internal string Problem => targetProblem ?? bodyProblem;

        [MenuItem(Menu, false, 14)]
        private static void Open(MenuCommand command)
        {
            // Hierarchyの右クリックでは、選択した数だけ呼ばれる。1回で全部を扱うので、2回目からは何もしない
            if (command.context && command.context != Selection.activeGameObject) return;
            var window = Resources.FindObjectsOfTypeAll<ShapeChangerShortcutWindow>().FirstOrDefault();
            if (!window)
            {
                window = CreateInstance<ShapeChangerShortcutWindow>();
                window.titleContent = new GUIContent(Title);
                window.minSize = new Vector2(380, 320);
                var main = EditorGUIUtility.GetMainWindowPosition();
                var size = new Vector2(420, 460);
                window.position = new Rect(main.center - size / 2, size);
                window.ShowUtility();
            }
            window.SetTargets(Selection.gameObjects);
            window.Focus();
        }

        [MenuItem(Menu, true)]
        private static bool CanOpen() => Selection.gameObjects.Length != 0 && !EditorApplication.isPlayingOrWillChangePlaymode;

        private void OnEnable() => Undo.undoRedoPerformed += MarkStale;
        private void OnDisable() => Undo.undoRedoPerformed -= MarkStale;

        // 画面を開いたまま、MA Shape ChangerをInspectorで変えられるので、戻ってきたときに印を更新する
        private void OnFocus() => MarkStale();
        private void OnHierarchyChange() => MarkStale();
        private void OnSelectionChange() => SetTargets(Selection.gameObjects);

        /// <summary>対象の服を替える。前の服のために付けたチェックは外す。</summary>
        internal void SetTargets(GameObject[] selected)
        {
            if (new HashSet<GameObject>(targets).SetEquals(selected)) return;
            targets = selected;
            rows = null;
            Repaint();
        }

        private void MarkStale()
        {
            stale = true;
            Repaint();
        }

        private void OnGUI()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("Play中は使えません。", MessageType.Info);
                return;
            }
            // 一覧の作り直しは、LayoutとRepaintで行数が変わらないようにLayoutで行う
            if ((rows == null || stale) && Event.current.type == EventType.Layout) LoadRows();
            if (rows == null) return;
            HandleKeys();

            EditorGUILayout.LabelField("対象の服", EditorStyles.miniLabel);
            EditorGUILayout.LabelField(targets.Any(t => t) ? TargetNames() : "なし", TargetStyle());
            if (targetProblem != null)
            {
                EditorGUILayout.HelpBox(targetProblem, MessageType.Info);
                DrawApplyButton();
                return;
            }
            EditorGUI.BeginChangeCheck();
            body = (SkinnedMeshRenderer)EditorGUILayout.ObjectField("素体", body, typeof(SkinnedMeshRenderer), true);
            if (EditorGUI.EndChangeCheck())
            {
                rows = null;
                Repaint();
                GUIUtility.ExitGUI();
            }
            if (targets.Where(t => t).Any(ShapeChangerShortcutOperations.HoldsSeveralClothes))
                EditorGUILayout.HelpBox("複数の服をまとめたものが選ばれています。中の服を1つだけ消しても、素体は元に戻りません。服ごとに変えたいときは、服を1つずつ選んでください。", MessageType.Warning);
            if (bodyProblem != null)
            {
                EditorGUILayout.HelpBox(bodyProblem, MessageType.Info);
                DrawApplyButton();
                return;
            }

            search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var row in rows.Where(IsVisible)) DrawRow(row);
            EditorGUILayout.EndScrollView();
            EditorGUILayout.LabelField("Delete: その部分を消す　Set: シェイプキーをその値にする", EditorStyles.miniLabel);

            DrawApplyButton();
        }

        private void DrawApplyButton()
        {
            var count = rows.Count(r => r.selected);
            using (new EditorGUI.DisabledScope(count == 0))
                if (GUILayout.Button(count == 0 ? "付ける" : $"付ける（{count}個）", GUILayout.Height(28))) ApplySelected();
        }

        private static GUIStyle TargetStyle() => new GUIStyle(EditorStyles.boldLabel) { fontSize = 15, wordWrap = true };

        private string TargetNames() => string.Join("、", targets.Where(t => t).Select(t => t.name));

        // 検索で隠れたまま付くことがないように、選んだものは常に出す
        private bool IsVisible(ShapeRow row) => row.selected ||
            row.setting.name.IndexOf(search.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;

        private static void DrawRow(ShapeRow row)
        {
            using (new EditorGUILayout.HorizontalScope())
            using (new EditorGUI.DisabledScope(row.configured))
            {
                row.selected = EditorGUILayout.ToggleLeft(row.setting.name, row.selected, GUILayout.MinWidth(120));
                if (row.configured)
                {
                    GUILayout.Label("設定済み", GUILayout.Width(120));
                    return;
                }
                if (row.usedBy.Length != 0)
                    GUILayout.Label(new GUIContent("使用中", string.Join("、", row.usedBy)), EditorStyles.miniLabel, GUILayout.Width(40));
                if (!row.selected) return;
                row.setting.type = (ShapeChangeType)EditorGUILayout.Popup((int)row.setting.type, Types, GUILayout.Width(64));
                using (new EditorGUI.DisabledScope(row.setting.type == ShapeChangeType.Delete))
                    row.setting.value = Mathf.Clamp(EditorGUILayout.FloatField(row.setting.value, GUILayout.Width(52)), 0, 100);
            }
        }

        private void HandleKeys()
        {
            // 文字を入力している間のEnterは、入力の確定に使う
            if (Event.current.type != EventType.KeyDown || EditorGUIUtility.editingTextField) return;
            if (Event.current.keyCode == KeyCode.Escape)
            {
                Close();
                GUIUtility.ExitGUI();
            }
            if (Event.current.keyCode != KeyCode.Return && Event.current.keyCode != KeyCode.KeypadEnter) return;
            Event.current.Use();
            if (rows.Any(r => r.selected)) ApplySelected();
        }

        /// <summary>対象と一覧を調べ直す。対象が同じなら、チェックと入れた値を残す。</summary>
        internal void LoadRows()
        {
            var old = (rows ?? new List<ShapeRow>()).Where(r => r.selected).ToDictionary(r => r.setting.name);
            stale = false;
            rows = new List<ShapeRow>();
            bodyProblem = null;
            targets = targets.Where(t => t).ToArray();
            targetProblem = ShapeChangerShortcutOperations.FindAvatar(targets, out avatar);
            if (targetProblem != null) return;
            if (!body || !body.transform.IsChildOf(avatar)) body = ShapeChangerShortcutOperations.FindBody(avatar, targets);
            bodyProblem = ShapeChangerShortcutOperations.CheckBody(avatar, targets, body);
            if (bodyProblem != null) return;
            rows = ShapeChangerShortcutOperations.BuildRows(avatar, targets, body);
            foreach (var row in rows.Where(r => !r.configured))
                if (old.TryGetValue(row.setting.name, out var kept))
                {
                    row.selected = true;
                    row.setting = kept.setting;
                }
        }

        /// <summary>選んだキーを付ける。続けて次の服を選べるように、画面は閉じない。</summary>
        private void ApplySelected()
        {
            ShapeChangerShortcutOperations.Apply(targets, body, rows.Where(r => r.selected).Select(r => r.setting).ToArray());
            ShowNotification(new GUIContent($"「{TargetNames()}」に付けました"), 1);
            rows = null;
            Repaint();
            GUIUtility.ExitGUI();
        }
    }
}
