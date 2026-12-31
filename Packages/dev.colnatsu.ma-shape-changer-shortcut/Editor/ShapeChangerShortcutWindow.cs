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
        private const string Title = "MA Shape Changer ショートカット（非公式）";
        private static readonly string[] Kinds = { "靴", "靴以外" };
        private static readonly string[] Types = { "Delete", "Set" };

        // スクリプトの再コンパイル後も、開いたまま使えるように保存する
        [SerializeField] private GameObject[] targets;
        [SerializeField] private Transform avatar;
        [SerializeField] private SkinnedMeshRenderer body;
        [SerializeField] private bool forShoes;
        private List<ShapeRow> rows;
        private string bodyProblem;
        private string search = "";
        private Vector2 scroll;

        [MenuItem(Menu, false, 14)]
        private static void Open(MenuCommand command)
        {
            // Hierarchyの右クリックでは、選択した数だけ呼ばれる。1回で全部を扱うので、2回目からは何もしない
            if (command.context && command.context != Selection.activeGameObject) return;
            var selected = Selection.gameObjects;
            var problem = ShapeChangerShortcutOperations.FindAvatar(selected, out var avatar);
            if (problem != null)
            {
                EditorUtility.DisplayDialog(Title, problem, "閉じる");
                return;
            }
            Open(selected, avatar);
        }

        [MenuItem(Menu, true)]
        private static bool CanOpen() => Selection.gameObjects.Length != 0 && !EditorApplication.isPlayingOrWillChangePlaymode;

        internal static ShapeChangerShortcutWindow Open(GameObject[] selected, Transform avatar)
        {
            foreach (var old in Resources.FindObjectsOfTypeAll<ShapeChangerShortcutWindow>()) old.Close();
            var window = CreateInstance<ShapeChangerShortcutWindow>();
            window.titleContent = new GUIContent(Title);
            window.targets = selected;
            window.avatar = avatar;
            window.body = ShapeChangerShortcutOperations.FindBody(avatar, selected);
            window.forShoes = selected.All(ShapeChangerShortcutOperations.LooksLikeShoes);
            window.minSize = new Vector2(380, 320);
            var main = EditorGUIUtility.GetMainWindowPosition();
            var size = new Vector2(420, 460);
            window.position = new Rect(main.center - size / 2, size);
            window.ShowUtility();
            return window;
        }

        private void OnEnable() => Undo.undoRedoPerformed += Reload;
        private void OnDisable() => Undo.undoRedoPerformed -= Reload;

        private void Reload()
        {
            rows = null;
            Repaint();
        }

        private void OnGUI()
        {
            if (targets == null || targets.Length == 0 || targets.Any(t => !t) || !avatar || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("この画面を閉じて、服を選び直してください。", MessageType.Info);
                return;
            }
            // 一覧の作り直しは、LayoutとRepaintで行数が変わらないようにLayoutで行う
            if (rows == null && Event.current.type == EventType.Layout) LoadRows();
            if (rows == null) return;
            HandleKeys();

            EditorGUILayout.LabelField("服", string.Join("、", targets.Select(t => t.name)), EditorStyles.wordWrappedLabel);
            EditorGUI.BeginChangeCheck();
            body = (SkinnedMeshRenderer)EditorGUILayout.ObjectField("素体", body, typeof(SkinnedMeshRenderer), true);
            var kind = GUILayout.Toolbar(forShoes ? 0 : 1, Kinds);
            if (EditorGUI.EndChangeCheck())
            {
                forShoes = kind == 0;
                Reload();
                GUIUtility.ExitGUI();
            }
            if (targets.Any(ShapeChangerShortcutOperations.HoldsSeveralClothes))
                EditorGUILayout.HelpBox("複数の服をまとめたものが選ばれています。中の服を1つだけ消しても、素体は元に戻りません。服ごとに変えたいときは、服を1つずつ選んでください。", MessageType.Warning);
            if (bodyProblem != null)
            {
                EditorGUILayout.HelpBox(bodyProblem, MessageType.Info);
                return;
            }

            search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var row in rows.Where(IsVisible)) DrawRow(row);
            EditorGUILayout.EndScrollView();
            EditorGUILayout.LabelField("Delete: その部分を消す　Set: シェイプキーをその値にする", EditorStyles.miniLabel);

            var count = rows.Count(r => r.selected);
            using (new EditorGUI.DisabledScope(count == 0))
                if (GUILayout.Button(count == 0 ? "付ける" : $"付ける（{count}個）", GUILayout.Height(28))) ApplyAndClose();
        }

        // 検索で隠れたまま付くことがないように、選んだものは常に出す
        private bool IsVisible(ShapeRow row) => row.selected ||
            row.setting.name.IndexOf(search.Trim(), System.StringComparison.OrdinalIgnoreCase) >= 0;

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
            if (bodyProblem == null && rows.Any(r => r.selected)) ApplyAndClose();
        }

        private void LoadRows()
        {
            bodyProblem = ShapeChangerShortcutOperations.CheckBody(avatar, targets, body);
            rows = bodyProblem == null ? ShapeChangerShortcutOperations.BuildRows(targets, body, forShoes) : new List<ShapeRow>();
        }

        private void ApplyAndClose()
        {
            var settings = rows.Where(r => r.selected).Select(r => r.setting).ToArray();
            ShapeChangerShortcutOperations.Apply(targets, body, settings);
            ShapeChangerShortcutMemory.Remember(forShoes, settings);
            Close();
            GUIUtility.ExitGUI();
        }
    }
}
