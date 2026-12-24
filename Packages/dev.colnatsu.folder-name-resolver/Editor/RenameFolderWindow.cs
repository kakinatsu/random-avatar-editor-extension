using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace FolderNameResolver
{
    internal sealed class RenameFolderWindow : EditorWindow
    {
        private EditorWindow owner;
        private ImportSession session;
        private string folder;
        private string input;
        private bool focusInput;
        private string validatedInput;
        private int validatedRevision = -1;
        private ValidationResult candidateValidation;
        private Vector2 scroll;
        internal string OriginalName => ImportPlan.Name(folder);

        public static void Open(EditorWindow owner, ImportSession session, string folder)
        {
            if (!session.Plan.Folders.Contains(folder)) throw new ArgumentException("Assets 直下の最上位フォルダを選択してください。");
            var dialog = CreateInstance<RenameFolderWindow>();
            dialog.owner = owner;
            dialog.session = session;
            dialog.SelectFolder(folder);
            dialog.titleContent = new GUIContent("フォルダ名を変更");
            dialog.minSize = new Vector2(640, 580);
            dialog.position = new Rect(owner.position.center - new Vector2(340, 325), new Vector2(680, 650));
            dialog.ShowUtility();
        }

        internal void SelectFolder(string value)
        {
            folder = value;
            validatedInput = null;
            SetInput(ImportPlan.Name(session.Plan.Destination(folder, true)));
        }

        private void OnGUI()
        {
            if (!owner || session == null || !session.Matches(owner) || !session.ShowsAssets(owner)) { Close(); return; }
            KeyCode shortcut = Event.current.type == EventType.KeyDown ? Event.current.keyCode : KeyCode.None;
            DrawTarget();
            if (focusInput) GUI.FocusControl(null);
            GUI.SetNextControlName("FolderName");
            input = EditorGUILayout.TextField("新しいフォルダ名", input);
            if (focusInput) { EditorGUI.FocusTextInControl("FolderName"); focusInput = false; }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            DrawTemplates();
            string error = ImportPlan.ValidateName(ImportPlan.Name(folder), input);
            string preview = session.Plan.Destination(ImportPlan.Parent(folder), true) + "/" + input;
            EditorGUILayout.LabelField("変更後: " + preview, EditorStyles.wordWrappedLabel);
            int affected = session.Plan.Items.Count(x => x.OriginalPath == folder || x.OriginalPath.StartsWith(folder + "/", StringComparison.Ordinal));
            int selected = session.Plan.Items.Count(x => x.Selected && (x.OriginalPath == folder || x.OriginalPath.StartsWith(folder + "/", StringComparison.Ordinal)));
            EditorGUILayout.LabelField("影響する項目: " + affected + " / 選択中: " + selected);
            EditorGUILayout.HelpBox(error ?? "適用しても、Import を押すまでは取り込みません。", error == null ? MessageType.Info : MessageType.Error);
            if (error == null)
            {
                if (validatedInput != input || validatedRevision != session.Plan.Revision)
                {
                    session.SyncSelection();
                    var candidate = new ImportPlan(session.Plan.Items);
                    foreach (var rule in session.Plan.Renames) candidate.Renames.Add(rule.Key, rule.Value);
                    candidate.Rename(folder, input);
                    candidateValidation = ProjectValidation.Validate(candidate);
                    validatedInput = input;
                    validatedRevision = session.Plan.Revision;
                }
                PlanIssue issue = candidateValidation.Issues.FirstOrDefault(x => x.IsError) ?? candidateValidation.Issues.FirstOrDefault();
                if (issue != null) EditorGUILayout.HelpBox(issue.ToString(), issue.IsError ? MessageType.Error : MessageType.Warning);
                if (preview != folder && ImportSession.Exists(preview))
                    EditorGUILayout.HelpBox("既存の " + preview + " に合流します。既存フォルダの設定（GUID と meta）は残します。", MessageType.Info);
            }
            EditorGUILayout.EndScrollView();
            GUILayout.FlexibleSpace();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!session.Plan.Renames.ContainsKey(folder)))
                    if (GUILayout.Button("この変更を解除")) { session.Plan.Remove(folder); session.Apply(owner); Close(); GUIUtility.ExitGUI(); }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("キャンセル")) { Close(); GUIUtility.ExitGUI(); }
                using (new EditorGUI.DisabledScope(error != null))
                    if (GUILayout.Button("適用")) Apply();
            }
            if (shortcut != KeyCode.None)
            {
                if (shortcut == KeyCode.Escape) { Event.current.Use(); Close(); }
                else if ((shortcut == KeyCode.Return || shortcut == KeyCode.KeypadEnter) && error == null) { Event.current.Use(); Apply(); }
            }
        }

        private void DrawTarget()
        {
            string[] folders = session.Plan.Folders.OrderBy(x => x, StringComparer.Ordinal).ToArray();
            if (folders.Length == 1)
            {
                EditorGUILayout.LabelField("対象: " + session.Plan.Destination(folder, true), EditorStyles.wordWrappedLabel);
                return;
            }
            int current = Array.IndexOf(folders, folder);
            int next = EditorGUILayout.Popup("対象（" + folders.Length + " 個から選択）", current,
                folders.Select(x => ImportPlan.Name(session.Plan.Destination(x, true))).ToArray());
            if (next != current) { SelectFolder(folders[next]); GUIUtility.ExitGUI(); }
        }

        private void DrawTemplates()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("リネーム候補（入力中の名前から変換）", EditorStyles.boldLabel);
            DrawTemplate("前後の記号・空白を除去", RenameTemplate.TrimSymbols);
            DrawTemplate("先頭の数字を除去", RenameTemplate.TrimLeadingDigits);
            DrawTemplate("UpperCamelCase", RenameTemplate.UpperCamel);
            DrawTemplate("lowerCamelCase", RenameTemplate.LowerCamel);
            DrawTemplate("UPPER_SNAKE_CASE", RenameTemplate.UpperSnake);
            DrawTemplate("lower_snake_case", RenameTemplate.LowerSnake);
            EditorGUILayout.LabelField("ケース変換は半角英数字と _ の名前が対象です。数字は直前の単語に含めます。", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("元の名前に戻す", GUILayout.Width(130))) SetInput(OriginalName);
            EditorGUILayout.Space();
        }

        private void DrawTemplate(string label, RenameTemplate template)
        {
            bool converted = RenameTemplates.TryConvert(input, template, out string candidate);
            string reason = converted ? ImportPlan.ValidateName(OriginalName, candidate) :
                template == RenameTemplate.TrimSymbols ? "記号・空白を除去した名前が空です。" :
                template == RenameTemplate.TrimLeadingDigits ? "先頭の数字を除去した名前が空です。" : "半角英数字と _ を含む名前を入力してください。";
            if (reason == null && candidate == input) reason = "入力中の名前と同じ候補です。";
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent(label, reason), GUILayout.Width(180));
                EditorGUILayout.SelectableLabel(converted ? candidate : "（候補なし）",
                    EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                using (new EditorGUI.DisabledScope(reason != null))
                    if (GUILayout.Button(new GUIContent("使う", reason), GUILayout.Width(50))) ChooseTemplate(template);
            }
        }

        internal bool ChooseTemplate(RenameTemplate template)
        {
            if (!RenameTemplates.TryConvert(input, template, out string candidate) ||
                ImportPlan.ValidateName(OriginalName, candidate) != null) return false;
            SetInput(candidate);
            return true;
        }

        private void SetInput(string value)
        {
            input = value;
            // End editing the old TextField buffer before focusing the new candidate on the next event.
            focusInput = true;
            Repaint();
        }

        private void Apply()
        {
            session.Plan.Rename(folder, input);
            session.Apply(owner);
            Close();
            GUIUtility.ExitGUI();
        }
    }
}
