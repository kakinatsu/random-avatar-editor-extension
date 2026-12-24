using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Kakinatsu.UnityTools.AnimationClipReferenceSwapper
{
    internal sealed class PickerChoice
    {
        public string Value;
        public string Label;
        public bool Enabled = true;
    }
    internal sealed class SearchPicker : PopupWindowContent
    {
        private readonly PickerChoice[] choices;
        private readonly Action<string> select;
        private string query = "";
        private Vector2 scroll;
        private GUIStyle candidateStyle;
        private Rect viewport, content;
        public SearchPicker(PickerChoice[] choices, Action<string> select) { this.choices = choices; this.select = select; }
        public override Vector2 GetWindowSize() => new Vector2(560, 420);
        public override void OnGUI(Rect rect)
        {
            if (candidateStyle == null)
                candidateStyle = new GUIStyle(EditorStyles.miniButton)
                {
                    alignment = TextAnchor.MiddleLeft,
                    wordWrap = true,
                    fixedHeight = 0,
                    padding = new RectOffset(8, 8, 5, 5)
                };
            const float margin = 6;
            GUI.SetNextControlName("CandidateSearch");
            EditorGUI.BeginChangeCheck();
            query = EditorGUI.TextField(new Rect(margin, margin, rect.width - margin * 2, 20), "検索", query);
            if (EditorGUI.EndChangeCheck()) scroll = Vector2.zero;
            var matches = choices.Where(x => x.Label.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            EditorGUI.LabelField(new Rect(margin, 30, rect.width - margin * 2, 18),
                matches.Length + " 件（相対パス / 名前の部分一致）", EditorStyles.miniLabel);
            viewport = new Rect(margin, 52, rect.width - margin * 2, rect.height - 52 - margin);
            // Reserve the vertical scrollbar's width so long labels never widen the content.
            float width = Mathf.Max(1, viewport.width - GUI.skin.verticalScrollbar.fixedWidth - 4);
            var labels = matches.Select(x => new GUIContent(x.Label, x.Label)).ToArray();
            var heights = labels.Select(x => Mathf.Max(26, candidateStyle.CalcHeight(x, width))).ToArray();
            float height = heights.Sum() + Mathf.Max(0, matches.Length - 1) * 3;
            content = new Rect(0, 0, width, Mathf.Max(height, 44));
            scroll.x = 0;
            scroll = GUI.BeginScrollView(viewport, scroll, content, false, true);
            float y = 0;
            for (int i = 0; i < matches.Length; i++)
            {
                var choice = matches[i];
                using (new EditorGUI.DisabledScope(!choice.Enabled))
                    if (GUI.Button(new Rect(0, y, width, heights[i]), labels[i], candidateStyle))
                    {
                        select(choice.Value);
                        editorWindow.Close();
                        GUIUtility.ExitGUI();
                    }
                y += heights[i] + 3;
            }
            if (matches.Length == 0) EditorGUI.HelpBox(new Rect(0, 0, width, 44), "候補がありません。手入力も使用できます。", MessageType.Info);
            GUI.EndScrollView();
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape) editorWindow.Close();
        }
        public override void OnOpen() => editorWindow.Focus();
    }
}
